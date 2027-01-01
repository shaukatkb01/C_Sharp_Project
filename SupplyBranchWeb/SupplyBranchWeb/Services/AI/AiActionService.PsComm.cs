using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Helpers;

namespace SupplyBranchWeb.Services.AI
{
    public sealed partial class AiActionService
    {
        private const decimal PsMaxPrice = 10000m;
        private const int PsMaxQty = 1000000;
        private const int PsMaxDesignNo = 255;
        private const int PsMaxCommRemarksLength = 1000;

        private sealed class PsCommAddPayload
        {
            public int FileId { get; set; }
            public string FileNo { get; set; } = string.Empty;
            public int FileType { get; set; }
            public string FileTypeName { get; set; } = string.Empty;
            public string DateOfIssue { get; set; } = string.Empty;
            public decimal StampPrice { get; set; }
            public decimal SouvenirPrice { get; set; }
            public decimal FdcPrice { get; set; }
            public decimal LeafletPrice { get; set; }
            public decimal PostmarkPrice { get; set; }
            public int StampDesignNo { get; set; }
            public int SouvenirDesignNo { get; set; }
            public int StampQty { get; set; }
            public int SouvenirQty { get; set; }
            public int FdcQty { get; set; }
            public int StampFcQty { get; set; }
            public int LeafletQty { get; set; }
            public int PostmarkQty { get; set; }
            public string Remarks { get; set; } = string.Empty;
        }

        // -----------------------------------------------------------------
        // PS Comm Details - Add commemorative issue (PSCommController.Add rules + PSCommDAL.CreateIssue)
        // -----------------------------------------------------------------

        private ActionPreparation PreparePsCommAdd(JsonElement json, string user)
        {
            string fileIdText = CleanSingleLine(ReadText(json, "fileId"));
            string fileNoInput = CleanSingleLine(ReadText(json, "fileNo"));
            DataRow? pending = null;

            int lookupId = 0;
            if (fileIdText.Length > 0)
            {
                string digits = Regex.Replace(fileIdText, @"[^0-9]", string.Empty);
                if (digits.Length > 0 && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int parsedId) && parsedId > 0)
                    lookupId = parsedId;
            }

            if (lookupId > 0)
            {
                pending = _commDal.GetPendingFile(lookupId);
                if (pending == null)
                    return ActionPreparation.Fail("not_found",
                        $"No pending PS file was found with File ID #{lookupId}. Only files with File Type Commemorative, Commemorative with Souvenir, Special or Souvenir and status Pending can get a new issue. Ask me for pending PS files first, or use the Add Comm Details screen. Nothing was saved.",
                        $"fileId={lookupId}");
            }
            else if (fileNoInput.Length > 0)
            {
                DataTable pendingFiles = _commDal.GetPendingFiles();
                var exact = new List<DataRow>();
                var partial = new List<DataRow>();
                foreach (DataRow row in pendingFiles.Rows)
                {
                    string no = CleanSingleLine(Str(row, "FileNo"));
                    if (string.Equals(no, fileNoInput, StringComparison.OrdinalIgnoreCase))
                        exact.Add(row);
                    else if (no.Contains(fileNoInput, StringComparison.OrdinalIgnoreCase))
                        partial.Add(row);
                }

                List<DataRow> chosen = exact.Count > 0 ? exact : partial;
                if (chosen.Count == 0)
                    return ActionPreparation.Fail("not_found",
                        $"No pending PS file was found matching \"{Truncate(fileNoInput, 80)}\". Only files with File Type Commemorative, Commemorative with Souvenir, Special or Souvenir and status Pending can get a new issue. Ask me for pending PS files first, or use the Add Comm Details screen. Nothing was saved.");
                if (chosen.Count > 1)
                {
                    var sb = new StringBuilder();
                    sb.Append($"More than one pending PS file matches \"{Truncate(fileNoInput, 80)}\". Please write the full file number (or File ID):");
                    int n = 1;
                    foreach (DataRow row in chosen.Cast<DataRow>().Take(6))
                    {
                        sb.Append('\n').Append(n++).Append(". File ID: #").Append(ToInt(row["Id"]).ToString(CultureInfo.InvariantCulture))
                            .Append(" | File No: ").Append(Str(row, "FileNo"))
                            .Append(" | Type: ").Append(PsFileTypeLabel(ToInt(row["FileType"])))
                            .Append(" | Subject: ").Append(Truncate(Str(row, "FileSubject"), 80));
                    }
                    if (chosen.Count > 6)
                        sb.Append("\n\u2026and ").Append(chosen.Count - 6).Append(" more files.");
                    sb.Append(" Nothing was saved.");
                    return ActionPreparation.Fail("ambiguous", sb.ToString());
                }

                pending = chosen[0];
            }
            else
            {
                return ActionPreparation.Fail("file_required",
                    "Which pending PS file is this commemorative issue for? Write the File No (for example \"Ps.3-6/2026\") or the File ID. Ask me for \"pending PS files\" if you want the list. Nothing was saved.");
            }

            int fileId = ToInt(pending["Id"]);
            string pendingFileNo = CleanSingleLine(Str(pending, "FileNo"));
            int fileType = ToInt(pending["FileType"]);
            string fileTypeName = PsFileTypeLabel(fileType);
            string reference = $"fileId={fileId}";

            string dateInput = CleanSingleLine(ReadText(json, "dateOfIssue"));
            if (dateInput.Length == 0 || !TryParseDate(dateInput, out DateTime dateOfIssue) || dateOfIssue.Year < 1900 || dateOfIssue.Year > 2100)
                return ActionPreparation.Fail("validation_failed", "Commemorative issue draft not prepared and nothing was saved. Please select a valid Date of Issue (YYYY-MM-DD).", reference);

            if (!TryReadLooseDecimal(json, "stampPrice", out decimal stampPrice) ||
                !TryReadLooseDecimal(json, "souvenirPrice", out decimal souvenirPrice) ||
                !TryReadLooseDecimal(json, "fdcPrice", out decimal fdcPrice) ||
                !TryReadLooseDecimal(json, "leafletPrice", out decimal leafletPrice) ||
                !TryReadLooseDecimal(json, "postmarkPrice", out decimal postmarkPrice) ||
                !TryReadLooseInt(json, "stampDesignNo", out int stampDesignNo) ||
                !TryReadLooseInt(json, "souvenirDesignNo", out int souvenirDesignNo) ||
                !TryReadLooseInt(json, "stampQty", out int stampQty) ||
                !TryReadLooseInt(json, "souvenirQty", out int souvenirQty) ||
                !TryReadLooseInt(json, "fdcQty", out int fdcQty) ||
                !TryReadLooseInt(json, "stampFCQty", out int stampFcQty) ||
                !TryReadLooseInt(json, "leafletQty", out int leafletQty) ||
                !TryReadLooseInt(json, "postmarkQty", out int postmarkQty))
            {
                return ActionPreparation.Fail("validation_failed", "Commemorative issue draft not prepared and nothing was saved. Prices, design numbers and quantities must be numbers.", reference);
            }

            bool souvenirEnabled = fileType is 2 or 4;
            if (!souvenirEnabled)
            {
                souvenirPrice = 0m;
                souvenirDesignNo = 0;
                souvenirQty = 0;
            }

            string remarks = NormalizeRemarks(ReadText(json, "remarks"));
            List<string> errors = ValidatePsCommValues(
                fileType, stampPrice, souvenirPrice, fdcPrice, leafletPrice, postmarkPrice,
                stampDesignNo, souvenirDesignNo, stampFcQty, stampQty, souvenirQty, fdcQty, leafletQty, postmarkQty, remarks);
            if (errors.Count > 0)
                return ActionPreparation.Fail("validation_failed", "Commemorative issue draft not prepared and nothing was saved. " + string.Join(" ", errors), reference);

            string nextIssueNo = _commDal.GetNextIssueNumber(dateOfIssue.Year);
            var fields = new List<AiActionField>
            {
                new() { Label = "Pending File", Value = $"#{fileId} - {pendingFileNo} - {fileTypeName}" },
                new() { Label = "Issue No (preview)", Value = $"{nextIssueNo} (next number for {dateOfIssue.Year}; computed again when you confirm)" },
                new() { Label = "Date of Issue", Value = FormatDate(dateOfIssue), Emphasize = true },
                new() { Label = "Stamp Price", Value = "Rs. " + FormatAmount(stampPrice), Emphasize = true },
                new() { Label = "Stamp Design No", Value = stampDesignNo.ToString(CultureInfo.InvariantCulture), Emphasize = true },
                new() { Label = "Stamp Printing Qty", Value = stampQty.ToString(CultureInfo.InvariantCulture), Emphasize = true },
                new() { Label = "Free of Cost Stamp Qty", Value = stampFcQty.ToString(CultureInfo.InvariantCulture), Emphasize = true },
                new() { Label = "FDC Price", Value = "Rs. " + FormatAmount(fdcPrice) },
                new() { Label = "FDC Qty", Value = fdcQty.ToString(CultureInfo.InvariantCulture) },
                new() { Label = "Leaflet Price", Value = "Rs. " + FormatAmount(leafletPrice) },
                new() { Label = "Leaflet Qty", Value = leafletQty.ToString(CultureInfo.InvariantCulture) },
                new() { Label = "Postmark Price", Value = "Rs. " + FormatAmount(postmarkPrice) },
                new() { Label = "Postmark Qty", Value = postmarkQty.ToString(CultureInfo.InvariantCulture) },
                new() { Label = "Souvenir Price", Value = souvenirEnabled ? "Rs. " + FormatAmount(souvenirPrice) : "Not applicable (zeroed for this File Type)" },
                new() { Label = "Souvenir Design No", Value = souvenirEnabled ? souvenirDesignNo.ToString(CultureInfo.InvariantCulture) : "Not applicable (zeroed for this File Type)" },
                new() { Label = "Souvenir Qty", Value = souvenirEnabled ? souvenirQty.ToString(CultureInfo.InvariantCulture) : "Not applicable (zeroed for this File Type)" },
                new() { Label = "Remarks", Value = remarks.Length > 0 ? remarks : "(none)" }
            };

            var payload = new PsCommAddPayload
            {
                FileId = fileId,
                FileNo = pendingFileNo,
                FileType = fileType,
                FileTypeName = fileTypeName,
                DateOfIssue = dateOfIssue.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                StampPrice = stampPrice,
                SouvenirPrice = souvenirPrice,
                FdcPrice = fdcPrice,
                LeafletPrice = leafletPrice,
                PostmarkPrice = postmarkPrice,
                StampDesignNo = stampDesignNo,
                SouvenirDesignNo = souvenirDesignNo,
                StampQty = stampQty,
                SouvenirQty = souvenirQty,
                FdcQty = fdcQty,
                StampFcQty = stampFcQty,
                LeafletQty = leafletQty,
                PostmarkQty = postmarkQty,
                Remarks = remarks
            };

            var draft = new AiPendingAction
            {
                DraftId = NewDraftId(),
                UserName = user,
                CreatedUtc = DateTime.UtcNow,
                ActionType = TypePsCommAdd,
                ActionLabel = "Commemorative issue",
                Title = "Add commemorative issue draft - waiting for your confirmation",
                ConfirmLabel = "Confirm and add commemorative issue",
                Warning = "Saving uses the normal Comm Details Add screen rules and needs the POSTALSTAMP module permission. It inserts the issue into CommStamp, Design, StockPrice, StockPhilQuantity and StampImage, and marks this pending PS file as Issued (Status = 1) in one transaction - exactly like the Add Comm Details screen; the Issue No is computed again at save time. The assistant never approves, issues or changes any supply, indent or invoice status.",
                Fields = fields,
                PayloadJson = JsonSerializer.Serialize(payload),
                Reference = reference
            };

            return ActionPreparation.Ready(draft);
        }

        private AiActionHandlerResult ConfirmPsCommAdd(AiPendingAction draft)
        {
            PsCommAddPayload? payload = Deserialize<PsCommAddPayload>(draft.PayloadJson);
            if (payload == null || payload.FileId <= 0)
                return AiActionHandlerResult.ValidationFailed("Commemorative issue NOT saved. The draft data could not be read. Please ask again to prepare a new draft.");

            string reference = $"fileId={payload.FileId}";
            if (!TryParseDate(payload.DateOfIssue, out DateTime dateOfIssue) || dateOfIssue.Year < 1900 || dateOfIssue.Year > 2100)
                return AiActionHandlerResult.ValidationFailed("Commemorative issue NOT saved. Please select a valid Date of Issue.", reference);

            // Fresh check: the file must still be pending with an eligible file type (1..4, Status = 2).
            DataRow? pending = _commDal.GetPendingFile(payload.FileId);
            if (pending == null)
                return AiActionHandlerResult.ValidationFailed("Commemorative issue NOT saved. This file is no longer pending (it may already have an issue or its status changed). Please ask again or use the Add Comm Details screen.", reference);

            string pendingFileNo = CleanSingleLine(Str(pending, "FileNo"));
            int fileType = ToInt(pending["FileType"]);
            string fileTypeName = PsFileTypeLabel(fileType);
            DataTable fileTypes = _fileDal.GetFileTypes();
            string typeNameFromTable = PsFileTypeName(fileTypes, fileType);
            if (typeNameFromTable.StartsWith("Type #", StringComparison.Ordinal)) typeNameFromTable = fileTypeName;

            bool souvenirEnabled = fileType is 2 or 4;
            decimal souvenirPrice = souvenirEnabled ? payload.SouvenirPrice : 0m;
            int souvenirDesignNo = souvenirEnabled ? payload.SouvenirDesignNo : 0;
            int souvenirQty = souvenirEnabled ? payload.SouvenirQty : 0;
            string remarks = NormalizeRemarks(payload.Remarks);

            List<string> errors = ValidatePsCommValues(
                fileType, payload.StampPrice, souvenirPrice, payload.FdcPrice, payload.LeafletPrice, payload.PostmarkPrice,
                payload.StampDesignNo, souvenirDesignNo, payload.StampFcQty, payload.StampQty, souvenirQty,
                payload.FdcQty, payload.LeafletQty, payload.PostmarkQty, remarks);
            if (errors.Count > 0)
                return AiActionHandlerResult.ValidationFailed("Commemorative issue NOT saved. " + string.Join(" ", errors), reference);

            var input = new PSCommAddInput(
                payload.FileId,
                DateOnly.FromDateTime(dateOfIssue),
                payload.StampPrice, souvenirPrice, payload.FdcPrice, payload.LeafletPrice, payload.PostmarkPrice,
                payload.StampDesignNo, souvenirDesignNo,
                payload.StampQty, souvenirQty, payload.FdcQty, payload.StampFcQty, payload.LeafletQty, payload.PostmarkQty,
                remarks);

            PSCommCreateResult saved;
            try
            {
                saved = _commDal.CreateIssue(input);
            }
            catch (SqlException ex) when (ex.Number is 2601 or 2627)
            {
                _logger.LogWarning(ex, "AI PS comm add duplicate key for FileId {FileId}.", payload.FileId);
                return AiActionHandlerResult.ValidationFailed("Save Error (Data Rollbacked): this file already has an issue or a duplicate key was found. Nothing was saved. Please ask me for the pending PS files list again.", reference);
            }
            catch (SqlException ex)
            {
                _logger.LogError(ex, "AI PS comm add failed for FileId {FileId}.", payload.FileId);
                return AiActionHandlerResult.SaveFailed("Save Error (Data Rollbacked): the issue could not be saved. Please check the entered values and try again. Nothing was saved. Your draft is still pending - you can click \"Confirm and add commemorative issue\" again.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AI PS comm add failed for FileId {FileId}.", payload.FileId);
                return AiActionHandlerResult.SaveFailed("Save Error (Data Rollbacked): the issue could not be saved. Please try again. Nothing was saved. Your draft is still pending - you can click \"Confirm and add commemorative issue\" again.");
            }

            var reply = new StringBuilder();
            reply.AppendLine("Commemorative issue added successfully (confirmed by you).");
            reply.Append("Issue ID: ").AppendLine("#" + saved.IssueId.ToString(CultureInfo.InvariantCulture));
            reply.Append("Issue No: ").AppendLine(saved.IssueNo);
            reply.Append("File: ").AppendLine($"#{payload.FileId} - {pendingFileNo} - {typeNameFromTable}");
            reply.Append("Date of Issue: ").AppendLine(FormatDate(dateOfIssue));
            reply.Append("Stamp: Rs. ").Append(FormatAmount(payload.StampPrice)).Append(" | Design No: ").AppendLine(payload.StampDesignNo.ToString(CultureInfo.InvariantCulture));
            reply.Append("Stamp Printing Qty: ").AppendLine(payload.StampQty.ToString(CultureInfo.InvariantCulture));
            reply.Append("Free of Cost Stamp Qty: ").AppendLine(payload.StampFcQty.ToString(CultureInfo.InvariantCulture));
            reply.Append("FDC: Rs. ").Append(FormatAmount(payload.FdcPrice)).Append(" | Qty: ").AppendLine(payload.FdcQty.ToString(CultureInfo.InvariantCulture));
            reply.Append("Leaflet: Rs. ").Append(FormatAmount(payload.LeafletPrice)).Append(" | Qty: ").AppendLine(payload.LeafletQty.ToString(CultureInfo.InvariantCulture));
            reply.Append("Postmark: Rs. ").Append(FormatAmount(payload.PostmarkPrice)).Append(" | Qty: ").AppendLine(payload.PostmarkQty.ToString(CultureInfo.InvariantCulture));
            reply.Append("Souvenir: ").Append(souvenirEnabled ? "Rs. " + FormatAmount(souvenirPrice) + " | Design No: " + souvenirDesignNo.ToString(CultureInfo.InvariantCulture) + " | Qty: " + souvenirQty.ToString(CultureInfo.InvariantCulture) : "not applicable (zeroed for this File Type)").AppendLine();
            reply.Append("Remarks: ").AppendLine(remarks.Length > 0 ? remarks : "(none)");
            reply.AppendLine("Saved in one transaction with the same rules as the Add Comm Details screen; this PS file is now marked Issued because it has its commemorative issue. The assistant did not approve, issue or change any supply, indent or invoice status.");
            reply.Append("Open Comm Details: /PSComm/Correction?issueId=" + saved.IssueId.ToString(CultureInfo.InvariantCulture));

            var source = new AiChatSource
            {
                Tool = TypePsCommAdd,
                Label = "Commemorative issue added (confirmed by you)",
                Detail = $"{pendingFileNo} - Issue No {saved.IssueNo}",
                Rows = 1
            };

            return AiActionHandlerResult.Ok(reply.ToString().TrimEnd(), source, $"fileId={payload.FileId},issueId={saved.IssueId}", 1);
        }

        private static List<string> ValidatePsCommValues(
            int fileType,
            decimal stampPrice, decimal souvenirPrice, decimal fdcPrice, decimal leafletPrice, decimal postmarkPrice,
            int stampDesignNo, int souvenirDesignNo,
            int stampFcQty, int stampQty, int souvenirQty, int fdcQty, int leafletQty, int postmarkQty,
            string remarks)
        {
            var errors = new List<string>();

            // Exact legacy messages, in the same order as the Add Comm Details screen.
            if (stampPrice <= 0m || stampDesignNo <= 0)
                errors.Add("Stamp Price and Design Number are mandatory.");
            if (stampFcQty <= 0 || stampQty <= 0)
                errors.Add("Free of Cast Stamp and Stamp Printing Qty are mandatory!");
            if (fdcPrice <= 0m || leafletPrice <= 0m || fdcQty <= 0 || leafletQty <= 0)
                errors.Add("FDC and Leaflet details are mandatory!");
            if (fileType == 2 && (souvenirPrice <= 0m || souvenirDesignNo <= 0))
                errors.Add("Souvenir Price and Design NO are mandatory for this File Type!");

            if (stampPrice < 0 || stampPrice > PsMaxPrice
                || souvenirPrice < 0 || souvenirPrice > PsMaxPrice
                || fdcPrice < 0 || fdcPrice > PsMaxPrice
                || leafletPrice < 0 || leafletPrice > PsMaxPrice
                || postmarkPrice < 0 || postmarkPrice > PsMaxPrice)
            {
                errors.Add($"Prices must be between 0 and {PsMaxPrice:0}.");
            }

            if (stampDesignNo < 0 || stampDesignNo > PsMaxDesignNo || souvenirDesignNo < 0 || souvenirDesignNo > PsMaxDesignNo)
                errors.Add($"Design numbers must be between 0 and {PsMaxDesignNo}.");

            if (stampFcQty < 0 || stampFcQty > PsMaxQty
                || stampQty < 0 || stampQty > PsMaxQty
                || souvenirQty < 0 || souvenirQty > PsMaxQty
                || fdcQty < 0 || fdcQty > PsMaxQty
                || leafletQty < 0 || leafletQty > PsMaxQty
                || postmarkQty < 0 || postmarkQty > PsMaxQty)
            {
                errors.Add($"Quantities must be between 0 and {PsMaxQty}.");
            }

            if ((remarks?.Length ?? 0) > PsMaxCommRemarksLength)
                errors.Add($"Remarks cannot exceed {PsMaxCommRemarksLength} characters.");

            return errors;
        }

        private static bool TryReadLooseDecimal(JsonElement obj, string name, out decimal value)
        {
            value = 0m;
            if (!TryGetProperty(obj, name, out JsonElement element))
                return true;

            switch (element.ValueKind)
            {
                case JsonValueKind.Null:
                case JsonValueKind.Undefined:
                    return true;
                case JsonValueKind.Number:
                    return element.TryGetDecimal(out value);
                case JsonValueKind.String:
                    string raw = CleanSingleLine(element.GetString());
                    if (raw.Length == 0) return true;
                    return decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
                default:
                    return false;
            }
        }

        private static bool TryReadLooseInt(JsonElement obj, string name, out int value)
        {
            value = 0;
            if (!TryReadLooseDecimal(obj, name, out decimal parsed))
                return false;
            if (parsed != decimal.Truncate(parsed) || parsed < int.MinValue || parsed > int.MaxValue)
                return false;
            value = (int)parsed;
            return true;
        }

        private static string PsFileTypeLabel(int fileType) => fileType switch
        {
            1 => "Commemorative",
            2 => "Commemorative with Souvenir",
            3 => "Special",
            4 => "Souvenir",
            5 => "General",
            6 => "Other",
            _ => "Type #" + fileType.ToString(CultureInfo.InvariantCulture)
        };
    }
}
