using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SupplyBranchWeb.DataAccess;
using SupplyBranchWeb.Models;

namespace SupplyBranchWeb.Services.AI
{
    public sealed partial class AiActionService
    {
        private const int MaxIndentNoLength = 500;      // IndentMaster.IndentNo varchar(500)
        private const int MaxIndentRemarksLength = 500; // IndentMaster.Remarks nvarchar(500)
        private const int MaxIndentItems = 20;
        private const int MaxStockRemarksLength = 500;  // StockTransaction.Remarks nvarchar(500)
        private const int MaxStockReasonLength = 250;   // StockAdjustment.Reason varchar(250)
        private const int MaxStockQuantity = 1000000;

        private static readonly (int Id, string[] Aliases)[] IndentCategoryAliases =
        {
            (1, new[] { "public postage stamps", "public postage stamp", "public postage", "postage stamps", "postage stamp", "public" }),
            (2, new[] { "service postage stamps", "service postage stamp", "service postage", "service stamps", "service stamp", "service" }),
            (3, new[] { "acknowledgment due card", "acknowledgement due card", "acknowledgment due", "acknowledgement due", "ack due card", "acknowledgment", "acknowledgement", "ack", "adc" }),
            (4, new[] { "inland envelopes", "inland envelope", "envelopes", "envelope" }),
            (5, new[] { "post cards", "post card", "postcards", "postcard" })
        };

        private static readonly (int Id, string[] Aliases)[] StockCategoryAliases =
        {
            (1, new[] { "public postage stamps", "public postage stamp", "public postage", "postage stamps", "postage stamp", "public" }),
            (2, new[] { "service postage stamps", "service postage stamp", "service postage", "service stamps", "service stamp", "service" }),
            (3, new[] { "acknowledgment due card", "acknowledgement due card", "ack due card", "acknowledgment", "acknowledgement", "ack", "adc" }),
            (4, new[] { "inland envelopes", "inland envelope", "envelopes", "envelope" }),
            (5, new[] { "post cards", "post card", "postcard", "postcards" })
        };

        private sealed class IndentUpdatePayload
        {
            public int IndentID { get; set; }
            public string IndentNo { get; set; } = string.Empty;
            public string IndentDate { get; set; } = string.Empty;
            public int OfficeID { get; set; }
            public string OfficeName { get; set; } = string.Empty;
            public string Remarks { get; set; } = string.Empty;
            public List<IndentUpdateItem> Items { get; set; } = new();
        }

        private sealed class IndentUpdateItem
        {
            public int CategoryID { get; set; }
            public string CategoryName { get; set; } = string.Empty;
            public int DenominationID { get; set; }
            public decimal Denomination { get; set; }
            public int SheetQty { get; set; }
            public int PieceQty { get; set; }
            public int PiecesPerSheet { get; set; }
            public int TotalPieces { get; set; }
        }

        private sealed class StockPayload
        {
            public int CategoryID { get; set; }
            public string CategoryName { get; set; } = string.Empty;
            public int DenominationID { get; set; }
            public string Denomination { get; set; } = string.Empty;
            public string AdjustType { get; set; } = string.Empty;
            public int BoxQty { get; set; }
            public int PacketQty { get; set; }
            public int SheetQty { get; set; }
            public int StampQty { get; set; }
            /// <summary>Remarks for stock in; reason for stock adjustment.</summary>
            public string Remarks { get; set; } = string.Empty;
        }

        private ActionPreparation PrepareFromExtracted(string actionType, JsonElement json, string message, string user)
        {
            return actionType switch
            {
                TypeIndentUpdate => PrepareIndentUpdate(json, user),
                TypeStockIn => PrepareStockIn(json, user),
                TypeStockAdjustment => PrepareStockAdjustment(json, user),
                TypePsFileAdd => PreparePsFileAdd(json, user),
                TypePsFileUpdate => PreparePsFileUpdate(json, user),
                TypePsCommAdd => PreparePsCommAdd(json, user),
                _ => ActionPreparation.Fail("error", "That action is not supported by the assistant. Nothing was saved.")
            };
        }

        private AiActionHandlerResult ExecuteAction(AiPendingAction draft, string user)
        {
            return draft.ActionType switch
            {
                TypeIndentUpdate => ConfirmIndentUpdate(draft),
                TypeStockIn => ConfirmStockIn(draft),
                TypeStockAdjustment => ConfirmStockAdjustment(draft),
                TypePsFileAdd => ConfirmPsFileAdd(draft),
                TypePsFileUpdate => ConfirmPsFileUpdate(draft),
                TypePsCommAdd => ConfirmPsCommAdd(draft),
                _ => AiActionHandlerResult.ValidationFailed("That action is not supported by the assistant. Nothing was saved.")
            };
        }

        // -----------------------------------------------------------------
        // Indent correction (IndentController.Edit rules + IndentDAL.UpdateIndent)
        // -----------------------------------------------------------------

        private ActionPreparation PrepareIndentUpdate(JsonElement json, string user)
        {
            string indentIdText = CleanSingleLine(ReadText(json, "indentId"));
            string indentNoInput = CleanSingleLine(ReadText(json, "indentNo"));
            string officeInput = CleanSingleLine(ReadText(json, "office"));
            string dateInput = CleanSingleLine(ReadText(json, "indentDate"));
            string remarksInput = NormalizeRemarks(ReadText(json, "remarks"));
            bool remarksSpecified = ReadBool(json, "remarksSpecified");
            bool itemsSpecified = ReadBool(json, "itemsSpecified");

            int indentId = 0;
            if (indentIdText.Length > 0)
            {
                string digits = Regex.Replace(indentIdText, @"[^0-9]", string.Empty);
                if (digits.Length > 0 && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int parsedId) && parsedId > 0)
                    indentId = parsedId;
            }

            if (indentId <= 0 && indentNoInput.Length == 0)
            {
                AiIndentContext? remembered = _tools.GetRememberedIndent();
                if (remembered != null)
                    indentId = remembered.IndentID;
            }

            if (indentId <= 0 && indentNoInput.Length == 0)
            {
                return ActionPreparation.Fail("indent_required",
                    "Which existing indent should I correct? Write the Indent No (or Indent ID), or first look up the indent in this chat (for example \"Treasury Office Quetta ka last indent\") and then ask for its correction. Nothing was saved.");
            }

            DataRow? header;
            if (indentId > 0)
            {
                header = _indentDal.GetIndentHeader(indentId);
                if (header == null)
                    return ActionPreparation.Fail("not_found", $"No indent was found with Indent ID #{indentId}. Nothing was saved. Check the indent number, or ask me for an indent lookup first.", $"indentId={indentId}");
            }
            else
            {
                int? exactId = _indentDal.GetIndentIDByNo(indentNoInput);
                if (exactId.HasValue && exactId.Value > 0)
                {
                    indentId = exactId.Value;
                }
                else
                {
                    DataTable matches = _indentDal.SearchIndent(null, null, null, null, indentNoInput);
                    if (matches.Rows.Count == 0)
                        return ActionPreparation.Fail("not_found", $"No indent was found matching \"{Truncate(indentNoInput, 80)}\". Nothing was saved. Check the indent number, or ask me for an indent lookup first.");
                    if (matches.Rows.Count > 1)
                    {
                        var sb = new StringBuilder();
                        sb.Append($"More than one indent matches \"{Truncate(indentNoInput, 80)}\". Please write the full indent number (or Indent ID):");
                        int n = 1;
                        foreach (DataRow row in matches.Rows.Cast<DataRow>().Take(5))
                        {
                            DateTime? d = Date(row, "IndentDate");
                            sb.Append('\n').Append(n++).Append(". Indent No: ").Append(Str(row, "IndentNo"))
                                .Append(" | Indent ID: #").Append(ToInt(row["IndentID"]).ToString(CultureInfo.InvariantCulture))
                                .Append(" | Office: ").Append(Str(row, "OfficeName"))
                                .Append(" | Date: ").Append(d.HasValue ? d.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "(not set)");
                        }
                        if (matches.Rows.Count > 5)
                            sb.Append("\n\u2026and ").Append(matches.Rows.Count - 5).Append(" more indents.");
                        sb.Append(" Nothing was saved.");
                        return ActionPreparation.Fail("ambiguous", sb.ToString());
                    }

                    indentId = ToInt(matches.Rows[0]["IndentID"]);
                }

                header = _indentDal.GetIndentHeader(indentId);
                if (header == null)
                    return ActionPreparation.Fail("not_found", $"No indent was found matching \"{Truncate(indentNoInput, 80)}\". Nothing was saved.", $"indentId={indentId}");
            }

            string reference = $"indentId={indentId}";

            if (_indentDal.HasSupplyRecords(indentId))
            {
                return ActionPreparation.Fail("has_supply",
                    "Supply has already been processed for this indent, so it cannot be modified. Nothing was saved. Use the Indent correction screen only for indents with no supply.", reference);
            }

            string existingNo = Str(header, "IndentNo");
            int existingOfficeId = ToInt(header["OfficeID"]);
            DateTime existingDate = Date(header, "IndentDate") ?? DateTime.Today;
            string existingRemarks = NormalizeRemarks(Str(header, "Remarks"));
            string existingOfficeName = OfficeName(existingOfficeId);
            if (existingOfficeName.Length == 0) existingOfficeName = "Office #" + existingOfficeId.ToString(CultureInfo.InvariantCulture);

            string newIndentNo = indentNoInput.Length > 0 ? indentNoInput : existingNo;
            if (newIndentNo.Length == 0)
                return ActionPreparation.Fail("validation_failed", "Indent correction not prepared and nothing was saved. Indent No and office are required.", reference);
            if (newIndentNo.Length > MaxIndentNoLength)
                return ActionPreparation.Fail("validation_failed", $"Indent correction not prepared and nothing was saved. Indent No cannot exceed {MaxIndentNoLength} characters.", reference);

            DateTime newDate = existingDate;
            if (dateInput.Length > 0)
            {
                if (!TryParseDate(dateInput, out newDate) || newDate.Year < 2000 || newDate.Year > 2100)
                    return ActionPreparation.Fail("validation_failed", "Indent correction not prepared and nothing was saved. Indent Date must be a valid date (year 2000 to 2100).", reference);
            }

            int newOfficeId = existingOfficeId;
            string newOfficeName = existingOfficeName;
            if (officeInput.Length > 0)
            {
                AiOfficeMatch match = _tools.ResolveOfficeName(officeInput);
                if (match.Kind == AiOfficeMatchKind.Ambiguous)
                {
                    var sb = new StringBuilder("More than one office matches that name. Please write the full office name:");
                    int n = 1;
                    foreach (string candidate in match.Candidates)
                        sb.Append('\n').Append(n++).Append(". ").Append(candidate);
                    int remaining = match.TotalCandidates - match.Candidates.Count;
                    if (remaining > 0)
                        sb.Append("\n\u2026and ").Append(remaining).Append(" more offices.");
                    sb.Append(" Nothing was saved.");
                    return ActionPreparation.Fail("ambiguous", sb.ToString(), reference);
                }

                if (match.Kind == AiOfficeMatchKind.None)
                    return ActionPreparation.Fail("office_required", "No office was found matching that name. Please write the full office name (for example \"Treasury Office Quetta\"), or leave the office unchanged. Nothing was saved.", reference);

                newOfficeId = match.OfficeID;
                newOfficeName = match.OfficeName;
            }

            string newRemarks = remarksSpecified ? remarksInput : existingRemarks;
            if (newRemarks.Length > MaxIndentRemarksLength)
                return ActionPreparation.Fail("validation_failed", $"Indent correction not prepared and nothing was saved. Remarks cannot exceed {MaxIndentRemarksLength} characters.", reference);

            if (_indentDal.Exists(newIndentNo, indentId))
                return ActionPreparation.Fail("validation_failed", $"Indent correction not prepared and nothing was saved. Indent No '{newIndentNo}' already exists.", reference);

            DataTable categories = _indentDal.GetCategories();
            var denomCache = new Dictionary<int, DataTable>();
            var finalItems = new List<IndentUpdateItem>();

            if (itemsSpecified)
            {
                if (!TryGetProperty(json, "items", out JsonElement itemsEl) || itemsEl.ValueKind != JsonValueKind.Array)
                    return ActionPreparation.Fail("validation_failed", "Indent correction not prepared and nothing was saved. No items were found in the request; write the full corrected item list, or ask for a header-only correction.", reference);

                var itemErrors = new List<string>();
                int index = 0;
                foreach (JsonElement element in itemsEl.EnumerateArray())
                {
                    index++;
                    if (element.ValueKind != JsonValueKind.Object)
                    {
                        itemErrors.Add($"Item {index} is not valid.");
                        continue;
                    }

                    string catRaw = ReadText(element, "category");
                    string denomRaw = ReadText(element, "denomination");
                    if (!TryReadInt(element, "sheets", out int sheets) || !TryReadInt(element, "pieces", out int pieces))
                    {
                        itemErrors.Add($"Item {index}: sheets and pieces must be whole numbers.");
                        continue;
                    }

                    if (sheets < 0 || pieces < 0)
                    {
                        itemErrors.Add($"Item {index}: quantities cannot be negative.");
                        continue;
                    }

                    if (sheets > MaxStockQuantity || pieces > MaxStockQuantity)
                    {
                        itemErrors.Add($"Item {index}: quantities are too large.");
                        continue;
                    }

                    if (finalItems.Count >= MaxIndentItems)
                    {
                        itemErrors.Add($"An indent can have at most {MaxIndentItems} items.");
                        break;
                    }

                    DataRow? catRow = ResolveCategoryRow(categories, catRaw, IndentCategoryAliases);
                    if (catRow == null)
                    {
                        itemErrors.Add($"Item {index}: category \"{Truncate(CleanSingleLine(catRaw), 60)}\" is not recognised. Use Public Postage, Service Postage, Acknowledgment Due Card, Inland Envelopes or Post Card.");
                        continue;
                    }

                    int categoryId = ToInt(catRow["CategoryID"]);
                    string categoryName = CleanName(Str(catRow, "Name"));
                    DataTable options = GetDenomOptions(denomCache, categoryId);
                    DataRow? denomRow = ResolveDenomOption(options, denomRaw);
                    if (denomRow == null)
                    {
                        itemErrors.Add($"Item {index}: denomination \"{Truncate(CleanSingleLine(denomRaw), 40)}\" is not available for {categoryName}.");
                        continue;
                    }

                    int denominationId = ToInt(denomRow["DenominationID"]);
                    decimal denominationValue = ToDecimal(denomRow["Denomination"]);
                    int pps = ToInt(denomRow["PiecesPerSheet"]);
                    if (pps <= 0)
                    {
                        itemErrors.Add($"Item {index}: pieces per sheet is not configured for {categoryName} Rs. {FormatAmount(denominationValue)}.");
                        continue;
                    }

                    long total = (long)sheets * pps + pieces;
                    if (total <= 0)
                    {
                        itemErrors.Add($"Item {index} ({categoryName} Rs. {FormatAmount(denominationValue)}): sheets or pieces must be greater than zero.");
                        continue;
                    }

                    if (total > int.MaxValue)
                    {
                        itemErrors.Add($"Item {index}: total pieces is too large.");
                        continue;
                    }

                    if (finalItems.Any(x => x.CategoryID == categoryId && x.DenominationID == denominationId))
                    {
                        itemErrors.Add($"Item {index}: the same category and denomination is listed more than once.");
                        continue;
                    }

                    finalItems.Add(new IndentUpdateItem
                    {
                        CategoryID = categoryId,
                        CategoryName = categoryName,
                        DenominationID = denominationId,
                        Denomination = denominationValue,
                        SheetQty = sheets,
                        PieceQty = pieces,
                        PiecesPerSheet = pps,
                        TotalPieces = (int)total
                    });
                }

                if (itemErrors.Count > 0)
                    return ActionPreparation.Fail("validation_failed", "Indent correction not prepared and nothing was saved. " + string.Join(" ", itemErrors.Take(6)), reference);
            }
            else
            {
                DataTable existingDetails = _indentDal.GetIndentDetails(indentId);
                foreach (DataRow d in existingDetails.Rows)
                {
                    int categoryId = ToInt(d["CategoryID"]);
                    int denominationId = ToInt(d["DenominationID"]);
                    int sheets = ToInt(d["SheetQty"]);
                    int pieces = ToInt(d["PieceQty"]);
                    int pps = ToInt(d["PiecesPerSheet"]);
                    int total = ToInt(d["TotalPieces"]);
                    if (pps > 0)
                    {
                        long computed = (long)sheets * pps + pieces;
                        if (computed > 0 && computed <= int.MaxValue) total = (int)computed;
                    }

                    finalItems.Add(new IndentUpdateItem
                    {
                        CategoryID = categoryId,
                        CategoryName = CleanName(Str(d, "Category")),
                        DenominationID = denominationId,
                        Denomination = ToDecimal(d["Denomination"]),
                        SheetQty = sheets,
                        PieceQty = pieces,
                        PiecesPerSheet = pps,
                        TotalPieces = total
                    });
                }
            }

            if (finalItems.Count == 0)
                return ActionPreparation.Fail("validation_failed", "Indent correction not prepared and nothing was saved. Add at least one item to the indent.", reference);
            if (finalItems.Count > MaxIndentItems)
                return ActionPreparation.Fail("validation_failed", $"Indent correction not prepared and nothing was saved. An indent can have at most {MaxIndentItems} items.", reference);
            if (HasMixedServiceCategory(finalItems, categories))
                return ActionPreparation.Fail("validation_failed", "Indent correction not prepared and nothing was saved. Service Postage cannot be mixed with other categories in one indent. Keep Service Postage items alone, or remove them.", reference);

            bool changedNo = !string.Equals(newIndentNo, existingNo, StringComparison.Ordinal);
            bool changedOffice = newOfficeId != existingOfficeId;
            bool changedDate = newDate.Date != existingDate.Date;
            bool changedRemarks = !string.Equals(newRemarks, existingRemarks, StringComparison.Ordinal);
            int totalPieces = finalItems.Sum(i => i.TotalPieces);

            var fields = new List<AiActionField>
            {
                new() { Label = "Indent ID", Value = "#" + indentId.ToString(CultureInfo.InvariantCulture) },
                new() { Label = "Indent No", Value = changedNo ? $"{existingNo} -> {newIndentNo}" : newIndentNo, Emphasize = changedNo },
                new() { Label = "Office", Value = changedOffice ? $"{existingOfficeName} -> {newOfficeName}" : newOfficeName, Emphasize = changedOffice },
                new() { Label = "Indent Date", Value = changedDate ? $"{FormatDate(existingDate)} -> {FormatDate(newDate)}" : FormatDate(newDate), Emphasize = changedDate },
                new() { Label = "Remarks", Value = changedRemarks ? $"{(existingRemarks.Length > 0 ? existingRemarks : "(none)")} -> {(newRemarks.Length > 0 ? newRemarks : "(none)")}" : (newRemarks.Length > 0 ? newRemarks : "(none)"), Emphasize = changedRemarks },
                new() { Label = "Items", Value = itemsSpecified ? $"{finalItems.Count} item(s) - the full list from your message replaces the current items" : $"{finalItems.Count} existing item(s) kept unchanged", Emphasize = itemsSpecified }
            };
            var table = new AiActionTable { Columns = { "Category", "Denomination", "Sheets", "Loose pieces", "Pieces per sheet", "Total pieces" } };
            foreach (IndentUpdateItem item in finalItems)
            {
                table.Rows.Add(new List<string>
                {
                    item.CategoryName,
                    "Rs. " + FormatAmount(item.Denomination),
                    item.SheetQty.ToString(CultureInfo.InvariantCulture),
                    item.PieceQty.ToString(CultureInfo.InvariantCulture),
                    item.PiecesPerSheet.ToString(CultureInfo.InvariantCulture),
                    item.TotalPieces.ToString(CultureInfo.InvariantCulture)
                });
            }

            var payload = new IndentUpdatePayload
            {
                IndentID = indentId,
                IndentNo = newIndentNo,
                IndentDate = newDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                OfficeID = newOfficeId,
                OfficeName = newOfficeName,
                Remarks = newRemarks,
                Items = finalItems
            };

            var draft = new AiPendingAction
            {
                DraftId = NewDraftId(),
                UserName = user,
                CreatedUtc = DateTime.UtcNow,
                ActionType = TypeIndentUpdate,
                ActionLabel = "Indent correction",
                Title = "Indent correction draft - waiting for your confirmation",
                ConfirmLabel = "Confirm and save indent correction",
                Warning = "Saving uses the normal Indent correction rules and needs the Indent Correction permission. It updates the header and replaces the item list with the rows shown above; the indent status is not changed. Total pieces (all items): " + totalPieces.ToString(CultureInfo.InvariantCulture) + ". The assistant never approves, issues or changes status.",
                Fields = fields,
                Table = table,
                PayloadJson = JsonSerializer.Serialize(payload),
                Reference = reference
            };

            return ActionPreparation.Ready(draft);
        }

        private AiActionHandlerResult ConfirmIndentUpdate(AiPendingAction draft)
        {
            IndentUpdatePayload? payload = Deserialize<IndentUpdatePayload>(draft.PayloadJson);
            if (payload == null || payload.IndentID <= 0 || payload.Items == null || payload.Items.Count == 0)
                return AiActionHandlerResult.ValidationFailed("Indent correction NOT saved. The draft data could not be read. Please ask again to prepare a new draft.");

            string reference = $"indentId={payload.IndentID}";
            if (!TryParseDate(payload.IndentDate, out DateTime indentDate) || indentDate.Year < 2000 || indentDate.Year > 2100)
                return AiActionHandlerResult.ValidationFailed("Indent correction NOT saved. The indent date in the draft is not valid. Please ask again.", reference);

            DataTable categories = _indentDal.GetCategories();
            DataRow? header = _indentDal.GetIndentHeader(payload.IndentID);
            if (header == null)
                return AiActionHandlerResult.ValidationFailed("Indent correction NOT saved. This indent no longer exists.", reference);
            if (_indentDal.HasSupplyRecords(payload.IndentID))
                return AiActionHandlerResult.ValidationFailed("Indent correction NOT saved. Supply has already been processed for this indent, so it cannot be modified.", reference);

            string indentNo = CleanSingleLine(payload.IndentNo);
            if (indentNo.Length == 0 || indentNo.Length > MaxIndentNoLength || payload.OfficeID <= 0)
                return AiActionHandlerResult.ValidationFailed("Indent correction NOT saved. Indent No and office are required.", reference);
            if (_indentDal.Exists(indentNo, payload.IndentID))
                return AiActionHandlerResult.ValidationFailed($"Indent correction NOT saved. Indent No '{indentNo}' already exists.", reference);
            string officeName = OfficeName(payload.OfficeID);
            if (officeName.Length == 0)
                return AiActionHandlerResult.ValidationFailed($"Indent correction NOT saved. Office #{payload.OfficeID} was not found. Please ask again.", reference);
            string remarks = NormalizeRemarks(payload.Remarks);
            if (remarks.Length > MaxIndentRemarksLength)
                return AiActionHandlerResult.ValidationFailed($"Indent correction NOT saved. Remarks cannot exceed {MaxIndentRemarksLength} characters.", reference);

            var finalItems = new List<IndentUpdateItem>();
            var denomCache = new Dictionary<int, DataTable>();
            foreach (IndentUpdateItem item in payload.Items)
            {
                if (item.CategoryID <= 0 || item.DenominationID <= 0 || item.SheetQty < 0 || item.PieceQty < 0 ||
                    item.SheetQty > MaxStockQuantity || item.PieceQty > MaxStockQuantity)
                    return AiActionHandlerResult.ValidationFailed("Indent correction NOT saved. An item in the draft is no longer valid. Please ask again.", reference);

                DataRow? catRow = null;
                foreach (DataRow row in categories.Rows)
                {
                    if (ToInt(row["CategoryID"]) == item.CategoryID) { catRow = row; break; }
                }

                if (catRow == null)
                    return AiActionHandlerResult.ValidationFailed("Indent correction NOT saved. A category in the draft no longer exists. Please ask again.", reference);

                DataTable options = GetDenomOptions(denomCache, item.CategoryID);
                DataRow? denomRow = null;
                foreach (DataRow row in options.Rows)
                {
                    if (ToInt(row["DenominationID"]) == item.DenominationID) { denomRow = row; break; }
                }

                int pps = denomRow == null ? 0 : ToInt(denomRow["PiecesPerSheet"]);
                if (denomRow == null || pps <= 0 || pps != item.PiecesPerSheet)
                    return AiActionHandlerResult.ValidationFailed("Indent correction NOT saved. A denomination in the draft no longer exists or its pieces per sheet changed. Please ask again.", reference);

                long total = (long)item.SheetQty * pps + item.PieceQty;
                if (total <= 0 || total > int.MaxValue)
                    return AiActionHandlerResult.ValidationFailed("Indent correction NOT saved. An item has no valid quantity. Please ask again.", reference);

                finalItems.Add(new IndentUpdateItem
                {
                    CategoryID = item.CategoryID,
                    CategoryName = CleanName(Str(catRow, "Name")),
                    DenominationID = item.DenominationID,
                    Denomination = ToDecimal(denomRow["Denomination"]),
                    SheetQty = item.SheetQty,
                    PieceQty = item.PieceQty,
                    PiecesPerSheet = pps,
                    TotalPieces = (int)total
                });
            }

            if (finalItems.Count == 0)
                return AiActionHandlerResult.ValidationFailed("Indent correction NOT saved. Add at least one item to the indent.", reference);
            if (finalItems.Count > MaxIndentItems)
                return AiActionHandlerResult.ValidationFailed($"Indent correction NOT saved. An indent can have at most {MaxIndentItems} items.", reference);
            if (HasMixedServiceCategory(finalItems, categories))
                return AiActionHandlerResult.ValidationFailed("Indent correction NOT saved. Service Postage cannot be mixed with other categories in one indent.", reference);

            DataTable itemsTable = BuildIndentItemsTable(finalItems);
            var master = new IndentMasterModel
            {
                IndentID = payload.IndentID,
                IndentNo = indentNo,
                IndentDate = indentDate,
                OfficeID = payload.OfficeID,
                Remarks = remarks
            };

            bool ok;
            try
            {
                ok = _indentDal.UpdateIndent(master, itemsTable);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AI indent correction save failed for IndentID {IndentId}.", payload.IndentID);
                return AiActionHandlerResult.SaveFailed("The indent correction could not be saved right now. Nothing was saved. Your draft is still pending - you can click Confirm and save indent correction again.");
            }

            if (!ok)
                return AiActionHandlerResult.SaveFailed("The indent correction could not be saved right now. Nothing was saved. Your draft is still pending - you can click Confirm and save indent correction again.");

            int totalPieces = finalItems.Sum(i => i.TotalPieces);
            var reply = new StringBuilder();
            reply.AppendLine("Indent corrected successfully (confirmed by you).");
            reply.Append("Indent ID: #").AppendLine(payload.IndentID.ToString(CultureInfo.InvariantCulture));
            reply.Append("Indent No: ").AppendLine(indentNo);
            reply.Append("Office: ").AppendLine(officeName);
            reply.Append("Indent Date: ").AppendLine(FormatDate(indentDate));
            reply.Append("Remarks: ").AppendLine(remarks.Length > 0 ? remarks : "(none)");
            reply.Append("Items: ").AppendLine(finalItems.Count.ToString(CultureInfo.InvariantCulture));
            int number = 1;
            foreach (IndentUpdateItem item in finalItems)
            {
                reply.Append(number++).Append(". ").Append(item.CategoryName)
                    .Append(" | Rs. ").Append(FormatAmount(item.Denomination))
                    .Append(" | Sheets: ").Append(item.SheetQty.ToString(CultureInfo.InvariantCulture))
                    .Append(" | Loose pieces: ").Append(item.PieceQty.ToString(CultureInfo.InvariantCulture))
                    .Append(" | Pieces per sheet: ").Append(item.PiecesPerSheet.ToString(CultureInfo.InvariantCulture))
                    .Append(" | Total pieces: ").AppendLine(item.TotalPieces.ToString(CultureInfo.InvariantCulture));
            }

            reply.Append("Total pieces (all items): ").AppendLine(totalPieces.ToString(CultureInfo.InvariantCulture));
            reply.AppendLine("Saved with the same rules as the Indent correction screen (Indent Correction permission, no supply processed for this indent, unique indent number, at least one item, Service Postage not mixed with other categories). The indent status was not changed, and the assistant did not approve, issue or change any status.");
            reply.Append("Open Indent: /Indent/Details/").Append(payload.IndentID.ToString(CultureInfo.InvariantCulture));

            var source = new AiChatSource
            {
                Tool = TypeIndentUpdate,
                Label = "Indent correction (confirmed by you)",
                Detail = $"{indentNo} - {officeName} - {finalItems.Count} item(s)",
                Rows = finalItems.Count
            };

            return AiActionHandlerResult.Ok(reply.ToString().TrimEnd(), source, reference, finalItems.Count);
        }

        private static DataTable BuildIndentItemsTable(List<IndentUpdateItem> items)
        {
            DataTable dt = new DataTable();
            dt.Columns.Add("CategoryID", typeof(int));
            dt.Columns.Add("DenominationID", typeof(int));
            dt.Columns.Add("SheetQty", typeof(int));
            dt.Columns.Add("PieceQty", typeof(int));
            dt.Columns.Add("PiecesPerSheet", typeof(int));
            dt.Columns.Add("TotalPieces", typeof(int));

            foreach (IndentUpdateItem item in items)
            {
                DataRow row = dt.NewRow();
                row["CategoryID"] = item.CategoryID;
                row["DenominationID"] = item.DenominationID;
                row["SheetQty"] = item.SheetQty;
                row["PieceQty"] = item.PieceQty;
                row["PiecesPerSheet"] = item.PiecesPerSheet;
                row["TotalPieces"] = item.TotalPieces;
                dt.Rows.Add(row);
            }

            return dt;
        }

        private static bool HasMixedServiceCategory(List<IndentUpdateItem> items, DataTable categories)
        {
            int serviceCategoryId = 0;
            foreach (DataRow category in categories.Rows)
            {
                if (string.Equals(CleanSingleLine(Convert.ToString(category["Name"], CultureInfo.InvariantCulture)), "Service Postage", StringComparison.OrdinalIgnoreCase))
                {
                    serviceCategoryId = ToInt(category["CategoryID"]);
                    break;
                }
            }

            if (serviceCategoryId == 0) return false;
            bool hasService = items.Any(item => item.CategoryID == serviceCategoryId);
            bool hasOther = items.Any(item => item.CategoryID != serviceCategoryId);
            return hasService && hasOther;
        }

        private DataTable GetDenomOptions(Dictionary<int, DataTable> cache, int categoryId)
        {
            if (!cache.TryGetValue(categoryId, out DataTable? options))
            {
                options = _indentDal.GetDenominationEntryOptions(categoryId);
                cache[categoryId] = options;
            }

            return options;
        }

        private static DataRow? ResolveCategoryRow(DataTable categories, string? raw, (int Id, string[] Aliases)[] aliases)
        {
            string key = NormalizeKey(raw);
            if (key.Length == 0) return null;

            foreach (DataRow row in categories.Rows)
            {
                if (NormalizeKey(Str(row, "Name")) == key) return row;
            }

            foreach (var entry in aliases)
            {
                if (!entry.Aliases.Any(a => NormalizeKey(a) == key)) continue;
                foreach (DataRow row in categories.Rows)
                    if (ToInt(row["CategoryID"]) == entry.Id) return row;
            }

            string[] queryTokens = key.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (queryTokens.Length == 0) return null;

            foreach (DataRow row in categories.Rows)
            {
                string[] nameTokens = NormalizeKey(Str(row, "Name")).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (nameTokens.Length > 0 && queryTokens.All(t => nameTokens.Contains(t))) return row;
            }

            foreach (var entry in aliases)
            {
                bool aliasMatch = entry.Aliases.Any(a =>
                {
                    string[] aliasTokens = NormalizeKey(a).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    return aliasTokens.Length > 0 && queryTokens.All(t => aliasTokens.Contains(t));
                });
                if (!aliasMatch) continue;
                foreach (DataRow row in categories.Rows)
                    if (ToInt(row["CategoryID"]) == entry.Id) return row;
            }

            return null;
        }

        private static DataRow? ResolveDenomOption(DataTable options, string? raw)
        {
            string text = CleanSingleLine(raw);
            if (text.Length == 0) return null;
            Match number = Regex.Match(text, @"\d+(?:\.\d+)?");
            if (!number.Success || !decimal.TryParse(number.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal wanted))
                return null;

            foreach (DataRow row in options.Rows)
            {
                if (ToDecimal(row["Denomination"]) == wanted) return row;
            }

            return null;
        }

        private string OfficeName(int officeId)
        {
            if (officeId <= 0) return string.Empty;
            try
            {
                DataTable offices = _officeDal.GetByZone(0);
                foreach (DataRow row in offices.Rows)
                {
                    if (ToInt(row["OfficeID"]) == officeId) return CleanSingleLine(Str(row, "OfficeName"));
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not read the office name for office {OfficeId}.", officeId);
            }

            return string.Empty;
        }

        // -----------------------------------------------------------------
        // Stock In (StockController.In rules + StockDAL.StockIn)
        // -----------------------------------------------------------------

        private bool TryResolveStock(JsonElement json, out int categoryId, out string categoryName, out int denominationId, out string denominationText, out decimal denominationValue, out string error)
        {
            categoryId = 0;
            categoryName = string.Empty;
            denominationId = 0;
            denominationText = string.Empty;
            denominationValue = 0m;
            error = string.Empty;

            string categoryRaw = CleanSingleLine(ReadText(json, "category"));
            string denomRaw = CleanSingleLine(ReadText(json, "denomination"));
            if (categoryRaw.Length == 0 || denomRaw.Length == 0)
            {
                error = "Please select a category and denomination.";
                return false;
            }

            DataTable categories = _stockDal.GetCategories();
            DataRow? catRow = ResolveCategoryRow(categories, categoryRaw, StockCategoryAliases);
            if (catRow == null)
            {
                var names = categories.Rows.Cast<DataRow>()
                    .Select(r => CleanName(Str(r, "Name")))
                    .Where(n => n.Length > 0)
                    .ToList();
                error = $"Category \"{Truncate(categoryRaw, 60)}\" is not in the stock register." + (names.Count > 0 ? $" Available stock categories: {string.Join(", ", names)}." : string.Empty);
                return false;
            }

            categoryId = ToInt(catRow["CategoryID"]);
            categoryName = CleanName(Str(catRow, "Name"));

            DataTable denoms = _stockDal.GetDenominationsByCategory(categoryId);
            Match m = Regex.Match(denomRaw, @"\d+(?:\.\d+)?");
            if (!m.Success || !decimal.TryParse(m.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal wanted))
            {
                error = $"Denomination \"{Truncate(denomRaw, 40)}\" is not valid. Write the rupee amount, for example 10.";
                return false;
            }

            foreach (DataRow row in denoms.Rows)
            {
                string text = CleanSingleLine(Str(row, "Denomination"));
                Match dm = Regex.Match(text, @"\d+(?:\.\d+)?");
                if (!dm.Success || !decimal.TryParse(dm.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal dv)) continue;
                if (dv == wanted)
                {
                    denominationId = ToInt(row["DenominationID"]);
                    denominationText = text.Length > 0 ? text : "Rs. " + FormatAmount(dv) + "/-";
                    denominationValue = dv;
                    return true;
                }
            }

            var available = denoms.Rows.Cast<DataRow>()
                .Select(r => CleanSingleLine(Str(r, "Denomination")))
                .Where(x => x.Length > 0)
                .ToList();
            error = $"Denomination Rs. {FormatAmount(wanted)} is not in the stock register for {categoryName}." + (available.Count > 0 ? $" Available denominations: {string.Join(", ", available)}." : string.Empty);
            return false;
        }

        private ActionPreparation PrepareStockIn(JsonElement json, string user)
        {
            if (!TryResolveStock(json, out int categoryId, out string categoryName, out int denominationId, out string denominationText, out _, out string resolveError))
                return ActionPreparation.Fail("validation_failed", "Stock entry not prepared and nothing was saved. " + resolveError);

            if (!TryReadInt(json, "boxQty", out int box) || !TryReadInt(json, "packetQty", out int packet) ||
                !TryReadInt(json, "sheetQty", out int sheet) || !TryReadInt(json, "stampQty", out int stamp))
                return ActionPreparation.Fail("validation_failed", "Stock entry not prepared and nothing was saved. Box, packet, sheet and stamp quantities must be whole numbers.");
            if (box < 0 || packet < 0 || sheet < 0 || stamp < 0)
                return ActionPreparation.Fail("validation_failed", "Stock entry not prepared and nothing was saved. Quantities cannot be negative.");
            if ((long)box + packet + sheet + stamp <= 0)
                return ActionPreparation.Fail("validation_failed", "Stock entry not prepared and nothing was saved. Enter at least one quantity to add to stock.");
            if (box > MaxStockQuantity || packet > MaxStockQuantity || sheet > MaxStockQuantity || stamp > MaxStockQuantity)
                return ActionPreparation.Fail("validation_failed", "Stock entry not prepared and nothing was saved. Each quantity must be 1,000,000 or less.");

            string remarks = NormalizeRemarks(ReadText(json, "remarks"));
            if (remarks.Length > MaxStockRemarksLength)
                return ActionPreparation.Fail("validation_failed", $"Stock entry not prepared and nothing was saved. Remarks cannot exceed {MaxStockRemarksLength} characters.");

            string reference = $"categoryId={categoryId},denominationId={denominationId}";
            DataRow? current = _stockDal.GetStockMasterRow(categoryId, denominationId);
            int curBox = current == null ? 0 : ToInt(current["BoxQty"]);
            int curPacket = current == null ? 0 : ToInt(current["PacketQty"]);
            int curSheet = current == null ? 0 : ToInt(current["SheetQty"]);
            int curStamp = current == null ? 0 : ToInt(current["StampQty"]);

            var fields = new List<AiActionField>
            {
                new() { Label = "Category", Value = categoryName },
                new() { Label = "Denomination", Value = denominationText },
                new() { Label = "Add to stock", Value = QtyLine(box, packet, sheet, stamp), Emphasize = true },
                new() { Label = "Remarks", Value = remarks.Length > 0 ? remarks : "(none)" }
            };
            var table = new AiActionTable { Columns = { "Box", "Packet", "Sheet", "Stamp" } };
            table.Rows.Add(new List<string> { "Current stock", curBox.ToString(CultureInfo.InvariantCulture), curPacket.ToString(CultureInfo.InvariantCulture), curSheet.ToString(CultureInfo.InvariantCulture), curStamp.ToString(CultureInfo.InvariantCulture) });
            table.Rows.Add(new List<string> { "Add (stock in)", box.ToString(CultureInfo.InvariantCulture), packet.ToString(CultureInfo.InvariantCulture), sheet.ToString(CultureInfo.InvariantCulture), stamp.ToString(CultureInfo.InvariantCulture) });
            table.Rows.Add(new List<string> { "After save", ((long)curBox + box).ToString(CultureInfo.InvariantCulture), ((long)curPacket + packet).ToString(CultureInfo.InvariantCulture), ((long)curSheet + sheet).ToString(CultureInfo.InvariantCulture), ((long)curStamp + stamp).ToString(CultureInfo.InvariantCulture) });

            var payload = new StockPayload
            {
                CategoryID = categoryId,
                CategoryName = categoryName,
                DenominationID = denominationId,
                Denomination = denominationText,
                BoxQty = box,
                PacketQty = packet,
                SheetQty = sheet,
                StampQty = stamp,
                Remarks = remarks
            };

            var draft = new AiPendingAction
            {
                DraftId = NewDraftId(),
                UserName = user,
                CreatedUtc = DateTime.UtcNow,
                ActionType = TypeStockIn,
                ActionLabel = "Stock entry",
                Title = "Add stock draft - waiting for your confirmation",
                ConfirmLabel = "Confirm and add stock",
                Warning = "Saving uses the normal Stock In rules and needs the Stock In permission. Stock is added exactly as shown and the existing Stock In routine records the StockTransaction history. The assistant does not approve or issue any supply or indent.",
                Fields = fields,
                Table = table,
                PayloadJson = JsonSerializer.Serialize(payload),
                Reference = reference
            };

            return ActionPreparation.Ready(draft);
        }

        private AiActionHandlerResult ConfirmStockIn(AiPendingAction draft)
        {
            StockPayload? payload = Deserialize<StockPayload>(draft.PayloadJson);
            if (payload == null || payload.CategoryID <= 0 || payload.DenominationID <= 0)
                return AiActionHandlerResult.ValidationFailed("Stock entry NOT saved. The draft data could not be read. Please ask again to prepare a new draft.");

            string reference = $"categoryId={payload.CategoryID},denominationId={payload.DenominationID}";
            if (payload.BoxQty < 0 || payload.PacketQty < 0 || payload.SheetQty < 0 || payload.StampQty < 0)
                return AiActionHandlerResult.ValidationFailed("Stock entry NOT saved. Quantities cannot be negative.", reference);
            if ((long)payload.BoxQty + payload.PacketQty + payload.SheetQty + payload.StampQty <= 0)
                return AiActionHandlerResult.ValidationFailed("Stock entry NOT saved. Enter at least one quantity to add to stock.", reference);
            if (payload.BoxQty > MaxStockQuantity || payload.PacketQty > MaxStockQuantity || payload.SheetQty > MaxStockQuantity || payload.StampQty > MaxStockQuantity)
                return AiActionHandlerResult.ValidationFailed("Stock entry NOT saved. Each quantity must be 1,000,000 or less.", reference);
            string remarks = NormalizeRemarks(payload.Remarks);
            if (remarks.Length > MaxStockRemarksLength)
                return AiActionHandlerResult.ValidationFailed($"Stock entry NOT saved. Remarks cannot exceed {MaxStockRemarksLength} characters.", reference);

            // Fresh check against the same lists as the Stock In screen (categories / denominations in StockMaster).
            DataTable categories = _stockDal.GetCategories();
            DataRow? catRow = null;
            foreach (DataRow row in categories.Rows)
            {
                if (ToInt(row["CategoryID"]) == payload.CategoryID) { catRow = row; break; }
            }

            if (catRow == null)
                return AiActionHandlerResult.ValidationFailed("Stock entry NOT saved. The selected category is no longer in the stock register. Please ask again.", reference);

            string categoryName = CleanName(Str(catRow, "Name"));
            DataTable denoms = _stockDal.GetDenominationsByCategory(payload.CategoryID);
            string denominationText = string.Empty;
            foreach (DataRow row in denoms.Rows)
            {
                if (ToInt(row["DenominationID"]) == payload.DenominationID)
                {
                    denominationText = CleanSingleLine(Str(row, "Denomination"));
                    break;
                }
            }

            if (denominationText.Length == 0)
                return AiActionHandlerResult.ValidationFailed("Stock entry NOT saved. The selected denomination is no longer in the stock register for this category. Please ask again.", reference);

            DataRow? before = _stockDal.GetStockMasterRow(payload.CategoryID, payload.DenominationID);
            int beforeBox = before == null ? 0 : ToInt(before["BoxQty"]);
            int beforePacket = before == null ? 0 : ToInt(before["PacketQty"]);
            int beforeSheet = before == null ? 0 : ToInt(before["SheetQty"]);
            int beforeStamp = before == null ? 0 : ToInt(before["StampQty"]);

            bool ok;
            try
            {
                ok = _stockDal.StockIn(payload.CategoryID, payload.DenominationID, payload.BoxQty, payload.PacketQty,
                    payload.SheetQty, payload.StampQty, remarks, _currentUser.UserId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AI stock in save failed for category {CategoryId}, denomination {DenominationId}.", payload.CategoryID, payload.DenominationID);
                return AiActionHandlerResult.SaveFailed("The stock entry could not be saved right now. Nothing was saved. Your draft is still pending - you can click Confirm and add stock again.");
            }

            if (!ok)
                return AiActionHandlerResult.SaveFailed("The stock entry could not be saved right now. Nothing was saved. Your draft is still pending - you can click Confirm and add stock again.");

            int afterBox = beforeBox + payload.BoxQty;
            int afterPacket = beforePacket + payload.PacketQty;
            int afterSheet = beforeSheet + payload.SheetQty;
            int afterStamp = beforeStamp + payload.StampQty;
            try
            {
                DataRow? afterRow = _stockDal.GetStockMasterRow(payload.CategoryID, payload.DenominationID);
                if (afterRow != null)
                {
                    afterBox = ToInt(afterRow["BoxQty"]);
                    afterPacket = ToInt(afterRow["PacketQty"]);
                    afterSheet = ToInt(afterRow["SheetQty"]);
                    afterStamp = ToInt(afterRow["StampQty"]);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not read back the stock row after AI stock in for category {CategoryId}, denomination {DenominationId}.", payload.CategoryID, payload.DenominationID);
            }

            var reply = new StringBuilder();
            reply.AppendLine("Stock added successfully (confirmed by you).");
            reply.Append("Category: ").AppendLine(categoryName);
            reply.Append("Denomination: ").AppendLine(denominationText);
            reply.Append("Added: ").AppendLine(QtyLine(payload.BoxQty, payload.PacketQty, payload.SheetQty, payload.StampQty));
            reply.Append("Previous stock: ").AppendLine(QtyLine(beforeBox, beforePacket, beforeSheet, beforeStamp));
            reply.Append("New stock: ").AppendLine(QtyLine(afterBox, afterPacket, afterSheet, afterStamp));
            reply.Append("Remarks: ").AppendLine(remarks.Length > 0 ? remarks : "(none)");
            reply.AppendLine("Saved with the same rules as the Stock In screen (Stock In permission, category and denomination from the stock register, non-negative quantities, at least one quantity). Stock history was recorded by the existing Stock In routine.");
            reply.Append("Open Stock Balance: /Stock/Balance");

            var source = new AiChatSource
            {
                Tool = TypeStockIn,
                Label = "Stock entry (confirmed by you)",
                Detail = $"{categoryName} - {denominationText} - added {QtyDelta(payload.BoxQty, payload.PacketQty, payload.SheetQty, payload.StampQty)}",
                Rows = 1
            };

            return AiActionHandlerResult.Ok(reply.ToString().TrimEnd(), source, reference, 1);
        }

        // -----------------------------------------------------------------
        // Stock adjustment (StockController.Adjustment rules + StockDAL.AdjustStock)
        // -----------------------------------------------------------------

        private ActionPreparation PrepareStockAdjustment(JsonElement json, string user)
        {
            if (!TryResolveStock(json, out int categoryId, out string categoryName, out int denominationId, out string denominationText, out _, out string resolveError))
                return ActionPreparation.Fail("validation_failed", "Stock adjustment not prepared and nothing was saved. " + resolveError);

            string type = CleanSingleLine(ReadText(json, "adjustType")).ToUpperInvariant();
            if (type != "ADD" && type != "LESS")
                return ActionPreparation.Fail("validation_failed", "Stock adjustment not prepared and nothing was saved. Select whether to add or remove stock (ADD or LESS).");

            if (!TryReadInt(json, "boxQty", out int box) || !TryReadInt(json, "packetQty", out int packet) ||
                !TryReadInt(json, "sheetQty", out int sheet) || !TryReadInt(json, "stampQty", out int stamp))
                return ActionPreparation.Fail("validation_failed", "Stock adjustment not prepared and nothing was saved. Box, packet, sheet and stamp quantities must be whole numbers.");
            if (box < 0 || packet < 0 || sheet < 0 || stamp < 0)
                return ActionPreparation.Fail("validation_failed", "Stock adjustment not prepared and nothing was saved. Quantities cannot be negative.");
            if ((long)box + packet + sheet + stamp <= 0)
                return ActionPreparation.Fail("validation_failed", "Stock adjustment not prepared and nothing was saved. Enter at least one quantity to adjust.");
            if (box > MaxStockQuantity || packet > MaxStockQuantity || sheet > MaxStockQuantity || stamp > MaxStockQuantity)
                return ActionPreparation.Fail("validation_failed", "Stock adjustment not prepared and nothing was saved. Each quantity must be 1,000,000 or less.");

            string reason = NormalizeRemarks(ReadText(json, "reason"));
            if (reason.Length > MaxStockReasonLength)
                return ActionPreparation.Fail("validation_failed", $"Stock adjustment not prepared and nothing was saved. Reason cannot exceed {MaxStockReasonLength} characters.");

            string reference = $"categoryId={categoryId},denominationId={denominationId}";
            DataRow? current = _stockDal.GetStockMasterRow(categoryId, denominationId);
            if (current == null)
                return ActionPreparation.Fail("validation_failed", "Stock adjustment not prepared and nothing was saved. No stock record exists for this category and denomination.", reference);

            int curBox = ToInt(current["BoxQty"]);
            int curPacket = ToInt(current["PacketQty"]);
            int curSheet = ToInt(current["SheetQty"]);
            int curStamp = ToInt(current["StampQty"]);
            int newBox = type == "ADD" ? curBox + box : Math.Max(0, curBox - box);
            int newPacket = type == "ADD" ? curPacket + packet : Math.Max(0, curPacket - packet);
            int newSheet = type == "ADD" ? curSheet + sheet : Math.Max(0, curSheet - sheet);
            int newStamp = type == "ADD" ? curStamp + stamp : Math.Max(0, curStamp - stamp);

            var fields = new List<AiActionField>
            {
                new() { Label = "Category", Value = categoryName },
                new() { Label = "Denomination", Value = denominationText },
                new() { Label = "Adjustment", Value = type == "ADD" ? "ADD (increase stock)" : "LESS (decrease stock, never below 0)", Emphasize = true },
                new() { Label = type == "ADD" ? "Add" : "Remove", Value = QtyLine(box, packet, sheet, stamp), Emphasize = true },
                new() { Label = "Reason", Value = reason.Length > 0 ? reason : "(none)" }
            };
            var table = new AiActionTable { Columns = { "Box", "Packet", "Sheet", "Stamp" } };
            table.Rows.Add(new List<string> { "Current stock", curBox.ToString(CultureInfo.InvariantCulture), curPacket.ToString(CultureInfo.InvariantCulture), curSheet.ToString(CultureInfo.InvariantCulture), curStamp.ToString(CultureInfo.InvariantCulture) });
            table.Rows.Add(new List<string> { "Adjust (" + type + ")", box.ToString(CultureInfo.InvariantCulture), packet.ToString(CultureInfo.InvariantCulture), sheet.ToString(CultureInfo.InvariantCulture), stamp.ToString(CultureInfo.InvariantCulture) });
            table.Rows.Add(new List<string> { "After save", newBox.ToString(CultureInfo.InvariantCulture), newPacket.ToString(CultureInfo.InvariantCulture), newSheet.ToString(CultureInfo.InvariantCulture), newStamp.ToString(CultureInfo.InvariantCulture) });

            var payload = new StockPayload
            {
                CategoryID = categoryId,
                CategoryName = categoryName,
                DenominationID = denominationId,
                Denomination = denominationText,
                AdjustType = type,
                BoxQty = box,
                PacketQty = packet,
                SheetQty = sheet,
                StampQty = stamp,
                Remarks = reason
            };

            var draft = new AiPendingAction
            {
                DraftId = NewDraftId(),
                UserName = user,
                CreatedUtc = DateTime.UtcNow,
                ActionType = TypeStockAdjustment,
                ActionLabel = "Stock adjustment",
                Title = "Stock adjustment draft - waiting for your confirmation",
                ConfirmLabel = "Confirm and save stock adjustment",
                Warning = "Saving uses the normal Stock adjustment rules and needs the Stock Adjustment permission. Quantities are added or removed exactly as shown; LESS never goes below zero, same as the stock adjustment screen.",
                Fields = fields,
                Table = table,
                PayloadJson = JsonSerializer.Serialize(payload),
                Reference = reference
            };

            return ActionPreparation.Ready(draft);
        }

        private AiActionHandlerResult ConfirmStockAdjustment(AiPendingAction draft)
        {
            StockPayload? payload = Deserialize<StockPayload>(draft.PayloadJson);
            if (payload == null || payload.CategoryID <= 0 || payload.DenominationID <= 0)
                return AiActionHandlerResult.ValidationFailed("Stock adjustment NOT saved. The draft data could not be read. Please ask again to prepare a new draft.");

            string reference = $"categoryId={payload.CategoryID},denominationId={payload.DenominationID}";
            string type = (payload.AdjustType ?? string.Empty).Trim().ToUpperInvariant();
            if (type != "ADD" && type != "LESS")
                return AiActionHandlerResult.ValidationFailed("Stock adjustment NOT saved. Select whether to add or remove stock.", reference);
            if (payload.BoxQty < 0 || payload.PacketQty < 0 || payload.SheetQty < 0 || payload.StampQty < 0)
                return AiActionHandlerResult.ValidationFailed("Stock adjustment NOT saved. Quantities cannot be negative.", reference);
            if ((long)payload.BoxQty + payload.PacketQty + payload.SheetQty + payload.StampQty <= 0)
                return AiActionHandlerResult.ValidationFailed("Stock adjustment NOT saved. Enter at least one quantity to adjust.", reference);
            if (payload.BoxQty > MaxStockQuantity || payload.PacketQty > MaxStockQuantity || payload.SheetQty > MaxStockQuantity || payload.StampQty > MaxStockQuantity)
                return AiActionHandlerResult.ValidationFailed("Stock adjustment NOT saved. Each quantity must be 1,000,000 or less.", reference);
            string reason = NormalizeRemarks(payload.Remarks);
            if (reason.Length > MaxStockReasonLength)
                return AiActionHandlerResult.ValidationFailed($"Stock adjustment NOT saved. Reason cannot exceed {MaxStockReasonLength} characters.", reference);

            DataTable categories = _stockDal.GetCategories();
            DataRow? catRow = null;
            foreach (DataRow row in categories.Rows)
            {
                if (ToInt(row["CategoryID"]) == payload.CategoryID) { catRow = row; break; }
            }

            if (catRow == null)
                return AiActionHandlerResult.ValidationFailed("Stock adjustment NOT saved. The selected category is no longer in the stock register. Please ask again.", reference);

            string categoryName = CleanName(Str(catRow, "Name"));
            DataTable denoms = _stockDal.GetDenominationsByCategory(payload.CategoryID);
            string denominationText = string.Empty;
            foreach (DataRow row in denoms.Rows)
            {
                if (ToInt(row["DenominationID"]) == payload.DenominationID)
                {
                    denominationText = CleanSingleLine(Str(row, "Denomination"));
                    break;
                }
            }

            if (denominationText.Length == 0)
                return AiActionHandlerResult.ValidationFailed("Stock adjustment NOT saved. The selected denomination is no longer in the stock register for this category. Please ask again.", reference);

            DataRow? before = _stockDal.GetStockMasterRow(payload.CategoryID, payload.DenominationID);
            if (before == null)
                return AiActionHandlerResult.ValidationFailed("Stock adjustment NOT saved. No stock record exists for this category and denomination.", reference);

            int beforeBox = ToInt(before["BoxQty"]);
            int beforePacket = ToInt(before["PacketQty"]);
            int beforeSheet = ToInt(before["SheetQty"]);
            int beforeStamp = ToInt(before["StampQty"]);

            bool ok;
            try
            {
                ok = _stockDal.AdjustStock(payload.CategoryID, payload.DenominationID, type,
                    payload.BoxQty, payload.PacketQty, payload.SheetQty, payload.StampQty, reason);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AI stock adjustment save failed for category {CategoryId}, denomination {DenominationId}.", payload.CategoryID, payload.DenominationID);
                return AiActionHandlerResult.SaveFailed("The stock adjustment could not be saved right now. Nothing was saved. Your draft is still pending - you can click Confirm and save stock adjustment again.");
            }

            if (!ok)
                return AiActionHandlerResult.SaveFailed("The stock adjustment could not be saved right now. Nothing was saved. Your draft is still pending - you can click Confirm and save stock adjustment again.");

            int afterBox = type == "ADD" ? beforeBox + payload.BoxQty : Math.Max(0, beforeBox - payload.BoxQty);
            int afterPacket = type == "ADD" ? beforePacket + payload.PacketQty : Math.Max(0, beforePacket - payload.PacketQty);
            int afterSheet = type == "ADD" ? beforeSheet + payload.SheetQty : Math.Max(0, beforeSheet - payload.SheetQty);
            int afterStamp = type == "ADD" ? beforeStamp + payload.StampQty : Math.Max(0, beforeStamp - payload.StampQty);
            try
            {
                DataRow? afterRow = _stockDal.GetStockMasterRow(payload.CategoryID, payload.DenominationID);
                if (afterRow != null)
                {
                    afterBox = ToInt(afterRow["BoxQty"]);
                    afterPacket = ToInt(afterRow["PacketQty"]);
                    afterSheet = ToInt(afterRow["SheetQty"]);
                    afterStamp = ToInt(afterRow["StampQty"]);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not read back the stock row after AI stock adjustment for category {CategoryId}, denomination {DenominationId}.", payload.CategoryID, payload.DenominationID);
            }

            var reply = new StringBuilder();
            reply.AppendLine("Stock adjusted successfully (confirmed by you).");
            reply.Append("Category: ").AppendLine(categoryName);
            reply.Append("Denomination: ").AppendLine(denominationText);
            reply.Append("Adjustment: ").AppendLine(type == "ADD" ? "ADD (increase)" : "LESS (decrease)");
            reply.Append(type == "ADD" ? "Added: " : "Removed: ").AppendLine(QtyLine(payload.BoxQty, payload.PacketQty, payload.SheetQty, payload.StampQty));
            reply.Append("Previous stock: ").AppendLine(QtyLine(beforeBox, beforePacket, beforeSheet, beforeStamp));
            reply.Append("New stock: ").AppendLine(QtyLine(afterBox, afterPacket, afterSheet, afterStamp));
            reply.Append("Reason: ").AppendLine(reason.Length > 0 ? reason : "(none)");
            reply.AppendLine("Saved with the same rules as the Stock adjustment screen (Stock Adjustment permission, existing stock record, non-negative quantities, at least one quantity). LESS never goes below zero.");
            reply.Append("Open Stock Balance: /Stock/Balance");

            var source = new AiChatSource
            {
                Tool = TypeStockAdjustment,
                Label = "Stock adjustment (confirmed by you)",
                Detail = $"{categoryName} - {denominationText} - {type} {QtyDelta(payload.BoxQty, payload.PacketQty, payload.SheetQty, payload.StampQty)}",
                Rows = 1
            };

            return AiActionHandlerResult.Ok(reply.ToString().TrimEnd(), source, reference, 1);
        }

        // -----------------------------------------------------------------
        // Shared helpers for this partial file
        // -----------------------------------------------------------------

        private static T? Deserialize<T>(string json) where T : class
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                return JsonSerializer.Deserialize<T>(json);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static string NormalizeRemarks(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;
            string text = value.Replace("\r\n", "\n").Replace('\r', '\n');
            var sb = new StringBuilder(text.Length);
            foreach (char ch in text)
            {
                if (ch == '\n' || !char.IsControl(ch))
                    sb.Append(ch);
            }

            return sb.ToString().Trim();
        }

        private static string QtyLine(int box, int packet, int sheet, int stamp) =>
            $"Box {box.ToString(CultureInfo.InvariantCulture)}, Packet {packet.ToString(CultureInfo.InvariantCulture)}, Sheet {sheet.ToString(CultureInfo.InvariantCulture)}, Stamp {stamp.ToString(CultureInfo.InvariantCulture)}";

        private static string QtyDelta(int box, int packet, int sheet, int stamp)
        {
            var parts = new List<string>();
            if (box > 0) parts.Add("Box " + box.ToString(CultureInfo.InvariantCulture));
            if (packet > 0) parts.Add("Packet " + packet.ToString(CultureInfo.InvariantCulture));
            if (sheet > 0) parts.Add("Sheet " + sheet.ToString(CultureInfo.InvariantCulture));
            if (stamp > 0) parts.Add("Stamp " + stamp.ToString(CultureInfo.InvariantCulture));
            return parts.Count > 0 ? string.Join(", ", parts) : "0";
        }
    }
}
