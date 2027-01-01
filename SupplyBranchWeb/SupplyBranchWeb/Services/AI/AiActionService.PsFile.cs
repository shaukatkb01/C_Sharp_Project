using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SupplyBranchWeb.Helpers;

namespace SupplyBranchWeb.Services.AI
{
    public sealed partial class AiActionService
    {
        private const int PsFileNoMaxLength = 150;  // FileIndex.FileNo nvarchar(150)
        private const int PsSubjectMaxLength = 255; // FileIndex.FileSubject nvarchar(255)
        private const int PsRemarkMaxLength = 255;  // FileIndex.Remark nvarchar(255)

        private static readonly (int Id, string[] Aliases)[] PsFileTypeAliases =
        {
            (1, new[] { "commemorative", "commemorative stamp", "commemorative postage stamp", "commemorative issue", "comm" }),
            (2, new[] { "commemorative with souvenir", "commemorative souvenir", "commemorative with souvenir sheet", "comm with souvenir", "comm souvenir" }),
            (3, new[] { "special", "special stamp", "special postage stamp" }),
            (4, new[] { "souvenir", "souvenir sheet" }),
            (5, new[] { "general", "general file" }),
            (6, new[] { "other", "other file" })
        };

        private sealed class PsFileAddPayload
        {
            public int FileType { get; set; }
            public string FileTypeName { get; set; } = string.Empty;
            public string FileNo { get; set; } = string.Empty;
            public bool AutoNumbered { get; set; }
            public string FileSubject { get; set; } = string.Empty;
            public string DateOfCreation { get; set; } = string.Empty;
            public string Remark { get; set; } = string.Empty;
            public int Status { get; set; }
        }

        private sealed class PsFileUpdatePayload
        {
            public int FileId { get; set; }
            public string ExistingFileNo { get; set; } = string.Empty;
            public bool Restricted { get; set; }
            public int NewFileType { get; set; }
            public string NewFileTypeName { get; set; } = string.Empty;
            public string NewFileNo { get; set; } = string.Empty;
            public string FileSubject { get; set; } = string.Empty;
            public string Remark { get; set; } = string.Empty;
        }

        // -----------------------------------------------------------------
        // PS File Index - Add (PSFileController.Add rules + PSFileDAL.InsertFile)
        // -----------------------------------------------------------------

        private ActionPreparation PreparePsFileAdd(JsonElement json, string user)
        {
            DataTable fileTypes = _fileDal.GetFileTypes();
            string typeRaw = CleanSingleLine(ReadText(json, "fileType"));
            if (!TryResolvePsFileType(fileTypes, typeRaw, out int fileType, out string fileTypeName))
            {
                return ActionPreparation.Fail("validation_failed",
                    "PS file draft not prepared and nothing was saved. Please select a valid File Type: Commemorative, Commemorative with Souvenir, Special, Souvenir, General or Other.");
            }

            bool autoNumbered = PostalStampLegacy.IsAutoNumberedType(fileType);
            string fileNoInput = CleanSingleLine(ReadText(json, "fileNo"));
            string fileNo = autoNumbered ? _fileDal.GenerateNewFileNumber() : fileNoInput;

            if (fileNo.Length == 0)
                return ActionPreparation.Fail("validation_failed",
                    "PS file draft not prepared and nothing was saved. Please give the File Number for General or Other file types.");
            if (fileNo.Length > PsFileNoMaxLength)
                return ActionPreparation.Fail("validation_failed",
                    $"PS file draft not prepared and nothing was saved. File Number cannot exceed {PsFileNoMaxLength} characters.");

            string subject = CleanSingleLine(ReadText(json, "fileSubject"));
            if (subject.Length == 0)
                return ActionPreparation.Fail("validation_failed",
                    "PS file draft not prepared and nothing was saved. File Subject is required.");
            if (subject.Length > PsSubjectMaxLength)
                return ActionPreparation.Fail("validation_failed",
                    $"PS file draft not prepared and nothing was saved. File Subject cannot exceed {PsSubjectMaxLength} characters.");

            string dateRaw = CleanSingleLine(ReadText(json, "dateOfCreation"));
            DateTime dateOfCreation;
            if (dateRaw.Length == 0)
            {
                dateOfCreation = DateTime.Today;
            }
            else if (!TryParseDate(dateRaw, out dateOfCreation) || dateOfCreation.Year < 1900 || dateOfCreation.Year > 2100)
            {
                return ActionPreparation.Fail("validation_failed",
                    "PS file draft not prepared and nothing was saved. Date of Creation must be a valid date (year 1900 to 2100).");
            }

            string remark = CleanSingleLine(ReadText(json, "remark"));
            if (remark.Length > PsRemarkMaxLength)
                return ActionPreparation.Fail("validation_failed",
                    $"PS file draft not prepared and nothing was saved. Remark cannot exceed {PsRemarkMaxLength} characters.");

            int status = PostalStampLegacy.StatusForType(fileType);
            string statusName = PostalStampLegacy.StatusName(status);
            var fields = new List<AiActionField>
            {
                new() { Label = "File Type", Value = $"{fileTypeName} (#{fileType})" },
                new() { Label = "File No", Value = autoNumbered ? $"{fileNo} (generated; the next number is taken again when you confirm)" : fileNo, Emphasize = true },
                new() { Label = "File Subject", Value = subject, Emphasize = true },
                new() { Label = "Date of Creation", Value = FormatDate(dateOfCreation) },
                new() { Label = "Status", Value = statusName },
                new() { Label = "Remark", Value = remark.Length > 0 ? remark : "(none)" }
            };

            var payload = new PsFileAddPayload
            {
                FileType = fileType,
                FileTypeName = fileTypeName,
                FileNo = autoNumbered ? string.Empty : fileNo,
                AutoNumbered = autoNumbered,
                FileSubject = subject,
                DateOfCreation = dateOfCreation.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Remark = remark,
                Status = status
            };

            var draft = new AiPendingAction
            {
                DraftId = NewDraftId(),
                UserName = user,
                CreatedUtc = DateTime.UtcNow,
                ActionType = TypePsFileAdd,
                ActionLabel = "PS file",
                Title = "Add PS file draft - waiting for your confirmation",
                ConfirmLabel = "Confirm and add PS file",
                Warning = "Saving uses the normal File Index Add rules and needs the POSTALSTAMP module permission. Commemorative, Commemorative with Souvenir, Special and Souvenir files get the next auto-generated number (Ps.3-n/yyyy) and status Pending; General and Other files keep the File Number you gave and status Not relating to CommFile. The assistant never approves, issues or changes any supply, indent or invoice status.",
                Fields = fields,
                PayloadJson = JsonSerializer.Serialize(payload),
                Reference = $"fileType={fileType}"
            };

            return ActionPreparation.Ready(draft);
        }

        private AiActionHandlerResult ConfirmPsFileAdd(AiPendingAction draft)
        {
            PsFileAddPayload? payload = Deserialize<PsFileAddPayload>(draft.PayloadJson);
            if (payload == null || payload.FileType <= 0)
                return AiActionHandlerResult.ValidationFailed("PS file NOT saved. The draft data could not be read. Please ask again to prepare a new draft.");

            if (!_fileDal.FileTypeExists(payload.FileType))
                return AiActionHandlerResult.ValidationFailed("PS file NOT saved. The selected File Type no longer exists. Please ask again.");

            DataTable fileTypes = _fileDal.GetFileTypes();
            string fileTypeName = PsFileTypeName(fileTypes, payload.FileType);
            bool autoNumbered = PostalStampLegacy.IsAutoNumberedType(payload.FileType);

            string subject = CleanSingleLine(payload.FileSubject);
            if (subject.Length == 0)
                return AiActionHandlerResult.ValidationFailed("PS file NOT saved. File Subject is required.");
            if (subject.Length > PsSubjectMaxLength)
                return AiActionHandlerResult.ValidationFailed($"PS file NOT saved. File Subject cannot exceed {PsSubjectMaxLength} characters.");

            string remark = CleanSingleLine(payload.Remark);
            if (remark.Length > PsRemarkMaxLength)
                return AiActionHandlerResult.ValidationFailed($"PS file NOT saved. Remark cannot exceed {PsRemarkMaxLength} characters.");

            if (!TryParseDate(payload.DateOfCreation, out DateTime dateOfCreation) || dateOfCreation.Year < 1900 || dateOfCreation.Year > 2100)
                return AiActionHandlerResult.ValidationFailed("PS file NOT saved. Date of Creation is not valid. Please ask again.");

            // Auto-numbered types always take the fresh next number at save time, same as the screen.
            string fileNo = autoNumbered ? _fileDal.GenerateNewFileNumber() : CleanSingleLine(payload.FileNo);
            if (fileNo.Length == 0)
                return AiActionHandlerResult.ValidationFailed("PS file NOT saved. File Number is required for General or Other file types.");
            if (fileNo.Length > PsFileNoMaxLength)
                return AiActionHandlerResult.ValidationFailed($"PS file NOT saved. File Number cannot exceed {PsFileNoMaxLength} characters.");

            int status = PostalStampLegacy.StatusForType(payload.FileType);
            string statusName = PostalStampLegacy.StatusName(status);
            string reference = $"fileType={payload.FileType}";

            bool ok;
            try
            {
                ok = _fileDal.InsertFile(payload.FileType, fileNo, subject, dateOfCreation, remark, status);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AI PS file add save failed for FileType {FileType}.", payload.FileType);
                return AiActionHandlerResult.SaveFailed("The PS file could not be saved right now. Nothing was saved. Your draft is still pending - you can click \"Confirm and add PS file\" again.");
            }

            if (!ok)
                return AiActionHandlerResult.SaveFailed("The PS file could not be saved right now. Nothing was saved. Your draft is still pending - you can click \"Confirm and add PS file\" again.");

            int newFileId = 0;
            try
            {
                DataTable files = _fileDal.GetFileList();
                foreach (DataRow row in files.Rows)
                {
                    if (string.Equals(CleanSingleLine(Str(row, "FileNo")), fileNo, StringComparison.OrdinalIgnoreCase))
                    {
                        newFileId = ToInt(row["Id"]);
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not read back the new PS file id for FileNo {FileNo}.", fileNo);
            }

            if (newFileId > 0)
                reference = $"fileId={newFileId}";

            var reply = new StringBuilder();
            reply.AppendLine("PS file added successfully (confirmed by you).");
            if (newFileId > 0)
                reply.Append("File ID: ").AppendLine("#" + newFileId.ToString(CultureInfo.InvariantCulture));
            reply.Append("File No: ").AppendLine(fileNo);
            reply.Append("File Type: ").AppendLine($"{fileTypeName} (#{payload.FileType})");
            reply.Append("File Subject: ").AppendLine(subject);
            reply.Append("Date of Creation: ").AppendLine(FormatDate(dateOfCreation));
            reply.Append("Status: ").AppendLine(statusName);
            reply.Append("Remark: ").AppendLine(remark.Length > 0 ? remark : "(none)");
            reply.AppendLine("Saved with the same rules as the File Index Add screen (POSTALSTAMP permission, File Subject required, auto-numbered Ps.3-n/yyyy for types 1-4, Pending status for types 1-4 and Not relating to CommFile for General/Other).");
            reply.Append("Open File Index: /PSFile/Correction");

            var source = new AiChatSource
            {
                Tool = TypePsFileAdd,
                Label = "PS file added (confirmed by you)",
                Detail = $"{fileNo} - {fileTypeName} - {statusName}",
                Rows = 1
            };

            return AiActionHandlerResult.Ok(reply.ToString().TrimEnd(), source, reference, 1);
        }

        // -----------------------------------------------------------------
        // PS File Index - Update (PSFileController.Correction rules + PSFileDAL.UpdateFile)
        // -----------------------------------------------------------------

        private ActionPreparation PreparePsFileUpdate(JsonElement json, string user)
        {
            string lookupIdText = CleanSingleLine(ReadText(json, "lookupFileId"));
            string lookupFileNo = CleanSingleLine(ReadText(json, "lookupFileNo"));
            string newTypeRaw = CleanSingleLine(ReadText(json, "newFileType"));
            string newFileNoInput = CleanSingleLine(ReadText(json, "newFileNo"));
            string subjectInput = CleanSingleLine(ReadText(json, "fileSubject"));
            bool subjectSpecified = ReadBool(json, "subjectSpecified");
            string remarkInput = CleanSingleLine(ReadText(json, "remark"));
            bool remarkSpecified = ReadBool(json, "remarkSpecified");

            int lookupId = 0;
            if (lookupIdText.Length > 0)
            {
                string digits = Regex.Replace(lookupIdText, @"[^0-9]", string.Empty);
                if (digits.Length > 0 && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int parsedId) && parsedId > 0)
                    lookupId = parsedId;
            }

            if (lookupId <= 0 && lookupFileNo.Length == 0)
            {
                return ActionPreparation.Fail("file_required",
                    "Which PS file should I update? Write the file number (for example \"Ps.3-5/2026\") or the File ID. Nothing was saved.");
            }

            DataRow? existing = null;
            if (lookupId > 0)
            {
                existing = _fileDal.GetFileById(lookupId);
                if (existing == null)
                    return ActionPreparation.Fail("not_found", $"No PS file was found with File ID #{lookupId}. Nothing was saved. Ask me for a file lookup first, or write the full file number.", $"fileId={lookupId}");
            }
            else
            {
                DataTable matches = _fileDal.SearchFiles(lookupFileNo, null);
                var exact = new List<DataRow>();
                var candidates = new List<DataRow>();
                foreach (DataRow row in matches.Rows)
                {
                    candidates.Add(row);
                    if (string.Equals(CleanSingleLine(Str(row, "FileNo")), lookupFileNo, StringComparison.OrdinalIgnoreCase))
                        exact.Add(row);
                }

                List<DataRow> chosen = exact.Count > 0 ? exact : candidates;
                if (chosen.Count == 0)
                    return ActionPreparation.Fail("not_found", $"No PS file was found matching \"{Truncate(lookupFileNo, 80)}\". Nothing was saved. Write the full file number (for example \"Ps.3-5/2026\") or the File ID.");
                if (chosen.Count > 1)
                {
                    var sb = new StringBuilder();
                    sb.Append($"More than one PS file matches \"{Truncate(lookupFileNo, 80)}\". Please write the full file number (or File ID):");
                    int n = 1;
                    foreach (DataRow row in chosen.Cast<DataRow>().Take(6))
                    {
                        sb.Append('\n').Append(n++).Append(". File ID: #").Append(ToInt(row["Id"]).ToString(CultureInfo.InvariantCulture))
                            .Append(" | File No: ").Append(Str(row, "FileNo"))
                            .Append(" | Type: ").Append(Str(row, "FileType"))
                            .Append(" | Status: ").Append(Str(row, "Status"))
                            .Append(" | Subject: ").Append(Truncate(Str(row, "FileSubject"), 80));
                    }
                    if (chosen.Count > 6)
                        sb.Append("\n\u2026and ").Append(chosen.Count - 6).Append(" more files.");
                    sb.Append(" Nothing was saved.");
                    return ActionPreparation.Fail("ambiguous", sb.ToString());
                }

                // SearchFiles returns the FileType NAME (joined from FileType table) while
                // GetFileById returns the numeric FileIndex.FileType; always normalise through
                // GetFileById so the numeric type (auto-numbered restriction) is used.
                lookupId = ToInt(chosen[0]["Id"]);
                existing = _fileDal.GetFileById(lookupId) ?? chosen[0];
            }

            string reference = $"fileId={lookupId}";
            int existingId = ToInt(existing["Id"]);
            int existingType = ToInt(existing["FileType"]);
            string existingFileNo = CleanSingleLine(Str(existing, "FileNo"));
            string existingSubject = CleanSingleLine(Str(existing, "FileSubject"));
            string existingRemark = CleanSingleLine(Str(existing, "Remark"));
            bool restricted = PostalStampLegacy.IsAutoNumberedType(existingType);

            DataTable fileTypes = _fileDal.GetFileTypes();
            string existingTypeName = PsFileTypeName(fileTypes, existingType);

            int newType = existingType;
            string newTypeName = existingTypeName;
            string newFileNo = existingFileNo;

            if (restricted)
            {
                // Same restriction as the File correction screen: for auto-numbered file types the
                // File Number and File Type cannot be changed (attempted changes are ignored).
            }
            else
            {
                if (newTypeRaw.Length > 0)
                {
                    if (!TryResolvePsFileType(fileTypes, newTypeRaw, out int parsedType, out string parsedName))
                        return ActionPreparation.Fail("validation_failed",
                            "PS file update not prepared and nothing was saved. Please select a valid File Type: Commemorative, Commemorative with Souvenir, Special, Souvenir, General or Other.", reference);
                    newType = parsedType;
                    newTypeName = parsedName;
                }

                if (newFileNoInput.Length > 0)
                    newFileNo = newFileNoInput;
            }

            if (newFileNo.Length == 0)
                return ActionPreparation.Fail("validation_failed", "PS file update not prepared and nothing was saved. File Number cannot be empty.", reference);
            if (newFileNo.Length > PsFileNoMaxLength)
                return ActionPreparation.Fail("validation_failed", $"PS file update not prepared and nothing was saved. File Number cannot exceed {PsFileNoMaxLength} characters.", reference);

            string newSubject = subjectSpecified ? subjectInput : existingSubject;
            if (newSubject.Length == 0)
                return ActionPreparation.Fail("validation_failed", "PS file update not prepared and nothing was saved. File Subject is required.", reference);
            if (newSubject.Length > PsSubjectMaxLength)
                return ActionPreparation.Fail("validation_failed", $"PS file update not prepared and nothing was saved. File Subject cannot exceed {PsSubjectMaxLength} characters.", reference);

            string newRemark = remarkSpecified ? remarkInput : existingRemark;
            if (newRemark.Length > PsRemarkMaxLength)
                return ActionPreparation.Fail("validation_failed", $"PS file update not prepared and nothing was saved. Remark cannot exceed {PsRemarkMaxLength} characters.", reference);

            bool changedType = newType != existingType;
            bool changedNo = !string.Equals(newFileNo, existingFileNo, StringComparison.Ordinal);
            bool changedSubject = !string.Equals(newSubject, existingSubject, StringComparison.Ordinal);
            bool changedRemark = !string.Equals(newRemark, existingRemark, StringComparison.Ordinal);
            if (!changedType && !changedNo && !changedSubject && !changedRemark)
                return ActionPreparation.Fail("validation_failed", "PS file update not prepared and nothing was saved. No change was found in your message. Tell me what to change (subject, remark or File Number).", reference);

            var fields = new List<AiActionField>
            {
                new() { Label = "File ID", Value = "#" + existingId.ToString(CultureInfo.InvariantCulture) },
                new() { Label = "File No", Value = changedNo ? $"{existingFileNo} -> {newFileNo}" : existingFileNo, Emphasize = changedNo },
                new() { Label = "File Type", Value = changedType ? $"{existingTypeName} -> {newTypeName}" : existingTypeName, Emphasize = changedType },
                new() { Label = "File Subject", Value = changedSubject ? $"{existingSubject} -> {newSubject}" : newSubject, Emphasize = changedSubject },
                new() { Label = "Remark", Value = changedRemark ? $"{(existingRemark.Length > 0 ? existingRemark : "(none)")} -> {(newRemark.Length > 0 ? newRemark : "(none)")}" : (newRemark.Length > 0 ? newRemark : "(none)"), Emphasize = changedRemark },
                new() { Label = "Date of Creation", Value = Date(existing, "DateOfCreation") is DateTime created ? FormatDate(created) + " (kept unchanged)" : "(not set; kept unchanged)" }
            };
            if (restricted)
            {
                fields.Add(new AiActionField
                {
                    Label = "Note",
                    Value = "This file is an auto-numbered type (Commemorative / Commemorative with Souvenir / Special / Souvenir), so File No and File Type stay unchanged - same rule as the File correction screen."
                });
            }

            var payload = new PsFileUpdatePayload
            {
                FileId = existingId,
                ExistingFileNo = existingFileNo,
                Restricted = restricted,
                NewFileType = newType,
                NewFileTypeName = newTypeName,
                NewFileNo = newFileNo,
                FileSubject = newSubject,
                Remark = newRemark
            };

            var draft = new AiPendingAction
            {
                DraftId = NewDraftId(),
                UserName = user,
                CreatedUtc = DateTime.UtcNow,
                ActionType = TypePsFileUpdate,
                ActionLabel = "PS file update",
                Title = "Update PS file draft - waiting for your confirmation",
                ConfirmLabel = "Confirm and update PS file",
                Warning = "Saving uses the normal File correction rules and needs the POSTALSTAMP module permission. Only the fields shown above are updated; Date of Creation, Status and the File Index Id stay unchanged. The assistant never approves, issues or changes any supply, indent or invoice status.",
                Fields = fields,
                PayloadJson = JsonSerializer.Serialize(payload),
                Reference = reference
            };

            return ActionPreparation.Ready(draft);
        }

        private AiActionHandlerResult ConfirmPsFileUpdate(AiPendingAction draft)
        {
            PsFileUpdatePayload? payload = Deserialize<PsFileUpdatePayload>(draft.PayloadJson);
            if (payload == null || payload.FileId <= 0)
                return AiActionHandlerResult.ValidationFailed("PS file update NOT saved. The draft data could not be read. Please ask again to prepare a new draft.");

            string reference = $"fileId={payload.FileId}";
            DataRow? existing = _fileDal.GetFileById(payload.FileId);
            if (existing == null)
                return AiActionHandlerResult.ValidationFailed("PS file update NOT saved. This file no longer exists. Please ask again.", reference);

            int existingType = ToInt(existing["FileType"]);
            string existingFileNo = CleanSingleLine(Str(existing, "FileNo"));
            bool restricted = PostalStampLegacy.IsAutoNumberedType(existingType);
            DataTable fileTypes = _fileDal.GetFileTypes();

            int fileTypeToSave;
            string fileNoToSave;
            if (restricted)
            {
                fileTypeToSave = existingType;
                fileNoToSave = existingFileNo;
            }
            else
            {
                fileTypeToSave = payload.NewFileType > 0 ? payload.NewFileType : existingType;
                if (!_fileDal.FileTypeExists(fileTypeToSave))
                    return AiActionHandlerResult.ValidationFailed("PS file update NOT saved. The selected File Type no longer exists. Please ask again.", reference);
                fileNoToSave = CleanSingleLine(payload.NewFileNo);
            }

            string fileTypeName = PsFileTypeName(fileTypes, fileTypeToSave);
            if (fileNoToSave.Length == 0)
                return AiActionHandlerResult.ValidationFailed("PS file update NOT saved. File Number cannot be empty.", reference);
            if (fileNoToSave.Length > PsFileNoMaxLength)
                return AiActionHandlerResult.ValidationFailed($"PS file update NOT saved. File Number cannot exceed {PsFileNoMaxLength} characters.", reference);

            string subject = CleanSingleLine(payload.FileSubject);
            if (subject.Length == 0)
                return AiActionHandlerResult.ValidationFailed("PS file update NOT saved. File Subject is required.", reference);
            if (subject.Length > PsSubjectMaxLength)
                return AiActionHandlerResult.ValidationFailed($"PS file update NOT saved. File Subject cannot exceed {PsSubjectMaxLength} characters.", reference);

            string remark = CleanSingleLine(payload.Remark);
            if (remark.Length > PsRemarkMaxLength)
                return AiActionHandlerResult.ValidationFailed($"PS file update NOT saved. Remark cannot exceed {PsRemarkMaxLength} characters.", reference);

            bool ok;
            try
            {
                ok = _fileDal.UpdateFile(payload.FileId, fileTypeToSave, fileNoToSave, subject, remark);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AI PS file update save failed for FileId {FileId}.", payload.FileId);
                return AiActionHandlerResult.SaveFailed("The PS file could not be updated right now. Nothing was saved. Your draft is still pending - you can click \"Confirm and update PS file\" again.");
            }

            if (!ok)
                return AiActionHandlerResult.SaveFailed("The PS file could not be updated right now. Nothing was saved. Your draft is still pending - you can click \"Confirm and update PS file\" again.");

            string statusText = PostalStampLegacy.StatusName(ToInt(existing["Status"]));
            var reply = new StringBuilder();
            reply.AppendLine("PS file updated successfully (confirmed by you).");
            reply.Append("File ID: ").AppendLine("#" + payload.FileId.ToString(CultureInfo.InvariantCulture));
            reply.Append("File No: ").AppendLine(fileNoToSave);
            reply.Append("File Type: ").AppendLine($"{fileTypeName} (#{fileTypeToSave})");
            reply.Append("File Subject: ").AppendLine(subject);
            reply.Append("Remark: ").AppendLine(remark.Length > 0 ? remark : "(none)");
            reply.Append("Status: ").AppendLine(statusText.Length > 0 ? statusText + " (unchanged)" : "(unchanged)");
            reply.AppendLine("Saved with the same rules as the File correction screen (POSTALSTAMP permission, File Subject required, Subject and Remark length limits, auto-numbered types keep File No and File Type). Date of Creation and Status were not changed; the assistant never approves, issues or changes any supply, indent or invoice status.");
            reply.Append("Open File Index: /PSFile/Correction");

            var source = new AiChatSource
            {
                Tool = TypePsFileUpdate,
                Label = "PS file updated (confirmed by you)",
                Detail = $"{fileNoToSave} - {fileTypeName}",
                Rows = 1
            };

            return AiActionHandlerResult.Ok(reply.ToString().TrimEnd(), source, reference, 1);
        }

        // -----------------------------------------------------------------
        // File type helpers
        // -----------------------------------------------------------------

        private static bool TryResolvePsFileType(DataTable fileTypes, string? raw, out int id, out string name)
        {
            id = 0;
            name = string.Empty;
            string key = NormalizeKey(raw);
            if (key.Length == 0)
                return false;

            // Numeric id ("3", "#3") when it exists in the FileType table.
            string digits = Regex.Replace(CleanSingleLine(raw), @"[^0-9]", string.Empty);
            if (digits.Length > 0 && digits.Length <= 3 &&
                int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int numeric))
            {
                foreach (DataRow row in fileTypes.Rows)
                {
                    if (ToInt(row["Id"]) == numeric)
                    {
                        id = numeric;
                        name = CleanName(Str(row, "FileType"));
                        return true;
                    }
                }
            }

            foreach (DataRow row in fileTypes.Rows)
            {
                if (NormalizeKey(Str(row, "FileType")) == key)
                {
                    id = ToInt(row["Id"]);
                    name = CleanName(Str(row, "FileType"));
                    return true;
                }
            }

            foreach (var entry in PsFileTypeAliases)
            {
                if (entry.Aliases.Any(a => NormalizeKey(a) == key))
                {
                    foreach (DataRow row in fileTypes.Rows)
                    {
                        if (ToInt(row["Id"]) == entry.Id)
                        {
                            id = entry.Id;
                            name = CleanName(Str(row, "FileType"));
                            return true;
                        }
                    }
                }
            }

            string[] queryTokens = key.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (queryTokens.Length == 0)
                return false;

            foreach (DataRow row in fileTypes.Rows)
            {
                string[] nameTokens = NormalizeKey(Str(row, "FileType")).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (nameTokens.Length > 0 && queryTokens.All(t => nameTokens.Contains(t)))
                {
                    id = ToInt(row["Id"]);
                    name = CleanName(Str(row, "FileType"));
                    return true;
                }
            }

            foreach (var entry in PsFileTypeAliases)
            {
                bool match = entry.Aliases.Any(a =>
                {
                    string[] aliasTokens = NormalizeKey(a).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    return aliasTokens.Length > 0 && queryTokens.All(t => aliasTokens.Contains(t));
                });
                if (!match) continue;
                foreach (DataRow row in fileTypes.Rows)
                {
                    if (ToInt(row["Id"]) == entry.Id)
                    {
                        id = entry.Id;
                        name = CleanName(Str(row, "FileType"));
                        return true;
                    }
                }
            }

            return false;
        }

        private static string PsFileTypeName(DataTable fileTypes, int id)
        {
            foreach (DataRow row in fileTypes.Rows)
            {
                if (ToInt(row["Id"]) == id)
                {
                    string name = CleanName(Str(row, "FileType"));
                    if (name.Length > 0) return name;
                }
            }

            return "Type #" + id.ToString(CultureInfo.InvariantCulture);
        }
    }
}
