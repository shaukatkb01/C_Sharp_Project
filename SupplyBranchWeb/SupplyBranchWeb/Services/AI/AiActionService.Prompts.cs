namespace SupplyBranchWeb.Services.AI
{
    public sealed partial class AiActionService
    {
        // -----------------------------------------------------------------
        // Extraction prompts (one per action type). The model only extracts
        // fields from the user's message; the app validates everything.
        // -----------------------------------------------------------------

        public const string IndentUpdateExtractionPrompt =
            """
            You extract fields for correcting an EXISTING indent in the Supply Branch Management System. The user writes in English, Urdu or Roman Urdu. You do not save anything: the app validates the fields, shows a draft and the user must confirm it.

            Reply with ONE JSON object only. No Markdown, no code fences, no explanation.
            Schema:
            {"indentId":"<numeric indent id only if written in this message, else empty>","indentNo":"<existing indent number written in this message, else empty>","office":"<NEW office name only if the user wants to change the office, else empty>","indentDate":"<NEW indent date YYYY-MM-DD only if the user wants to change the date, else empty>","remarks":"<new remarks text or empty>","remarksSpecified":false,"items":[{"category":"<category name>","denomination":"<rupee amount, for example 10>","sheets":0,"pieces":0}],"itemsSpecified":false}

            Rules:
            - Copy values exactly as written. Never invent values. Use "" or 0 when a value is not stated in this message.
            - "indentId" / "indentNo" identify the EXISTING indent to correct. Use only this message; never copy them from earlier chat messages. If the user says "is indent" / "this indent" / "us indent" without writing an indent number or id, use "".
            - "office" and "indentDate" are only for CHANGING them. If the user does not ask to change the office or the date, use "".
            - "remarksSpecified" is true only when the user gives remarks / a note to set on the indent; then "remarks" holds that text. Otherwise false and "remarks" is "".
            - "itemsSpecified" is true only when the user lists items (categories, denominations, sheets or loose pieces) that the corrected indent should contain. Then return the COMPLETE list of items the indent should have after the correction in "items". Each item has a category name (Public Postage, Service Postage, Acknowledgment Due Card, Inland Envelopes or Post Card), a denomination in rupees, and whole numbers for sheets and pieces (0 when not stated).
            - Do NOT output piecesPerSheet; the app reads it from the database.
            - If items are not stated, use "items":[] and "itemsSpecified":false - the app then keeps the existing items.
            - "indentDate" must be YYYY-MM-DD. If the user says today / aaj, use {TODAY}.
            """;

        public const string StockInExtractionPrompt =
            """
            You extract fields for adding stock (Stock In) in the Supply Branch Management System. The user writes in English, Urdu or Roman Urdu. You do not save anything: the app validates the fields, shows a draft and the user must confirm it.

            Reply with ONE JSON object only. No Markdown, no code fences, no explanation.
            Schema:
            {"category":"<stock category name>","denomination":"<rupee amount, for example 10>","boxQty":0,"packetQty":0,"sheetQty":0,"stampQty":0,"remarks":"<remarks or empty>"}

            Rules:
            - Copy values exactly as written. Never invent values. Use "" or 0 when a value is not stated in this message.
            - "category" is the stock category name the user wrote (for example Public Postage, Service Postage, Acknowledgment Due Card, Inland Envelopes, Post Card). Use "" if not stated.
            - "denomination" is the rupee value of the denomination (for example 10 for "Rs. 10" or "10 rupay"). Use "" if not stated.
            - "boxQty", "packetQty", "sheetQty", "stampQty" are whole numbers of boxes, packets, sheets and loose stamps to ADD. Use 0 when not stated. Map "sheet(s)" to sheetQty, "packet(s)" to packetQty, "box(es)" to boxQty and "stamp(s) / loose / piece(s)" to stampQty. Never put a number in more than one field unless the user explicitly gives each one.
            - "remarks" is the remarks text the user wants; otherwise "".
            """;

        public const string StockAdjustmentExtractionPrompt =
            """
            You extract fields for a stock adjustment in the Supply Branch Management System. The user writes in English, Urdu or Roman Urdu. You do not save anything: the app validates the fields, shows a draft and the user must confirm it.

            Reply with ONE JSON object only. No Markdown, no code fences, no explanation.
            Schema:
            {"category":"<stock category name>","denomination":"<rupee amount, for example 10>","adjustType":"<ADD or LESS>","boxQty":0,"packetQty":0,"sheetQty":0,"stampQty":0,"reason":"<reason or empty>"}

            Rules:
            - Copy values exactly as written. Never invent values. Use "" or 0 when a value is not stated in this message.
            - "category" is the stock category name the user wrote (for example Public Postage, Service Postage, Acknowledgment Due Card, Inland Envelopes, Post Card). Use "" if not stated.
            - "denomination" is the rupee value of the denomination (for example 10 for "Rs. 10" or "10 rupay"). Use "" if not stated.
            - "adjustType" must be "LESS" when the user wants to remove, decrease, deduct or reduce stock (less, minus, kam, ghata, nikal, deduct, reduce); "ADD" when the user wants to increase stock. Use "" if it is not clear.
            - "boxQty", "packetQty", "sheetQty", "stampQty" are whole numbers of boxes, packets, sheets and loose stamps to adjust. Use 0 when not stated. Map "sheet(s)" to sheetQty, "packet(s)" to packetQty, "box(es)" to boxQty and "stamp(s) / loose / piece(s)" to stampQty.
            - "reason" is the adjustment reason the user gives; otherwise "".
            """;

        public const string PsFileAddExtractionPrompt =
            """
            You extract fields for adding a Postal Stamp Branch file (File Index) in the Supply Branch Management System. The user writes in English, Urdu or Roman Urdu. You do not save anything: the app validates the fields, shows a draft and the user must confirm it.

            Reply with ONE JSON object only. No Markdown, no code fences, no explanation.
            Schema:
            {"fileType":"<file type name or number>","fileNo":"<file number only for General or Other file types, else empty>","fileSubject":"<file subject or empty>","dateOfCreation":"<YYYY-MM-DD or empty>","remark":"<remark or empty>"}

            Rules:
            - Copy values exactly as written. Never invent values. Use "" when not stated.
            - "fileType": Commemorative, Commemorative with Souvenir, Special, Souvenir, General or Other (or its number). Use "" if not stated.
            - "fileNo" only for General or Other file types. For types 1-4 (Commemorative, Commemorative with Souvenir, Special, Souvenir) leave "" because the app generates the next number automatically.
            - "fileSubject" is the subject text the user wants; "" if not stated.
            - "dateOfCreation" must be YYYY-MM-DD. If the user says today / aaj, use {TODAY}. Otherwise "" if not stated.
            - "remark" is the remark text the user wants; otherwise "".
            """;

        public const string PsFileUpdateExtractionPrompt =
            """
            You extract fields for updating an EXISTING Postal Stamp Branch file (File Index) in the Supply Branch Management System. The user writes in English, Urdu or Roman Urdu. You do not save anything: the app validates the fields, shows a draft and the user must confirm it.

            Reply with ONE JSON object only. No Markdown, no code fences, no explanation.
            Schema:
            {"lookupFileId":"<numeric file id of the existing file only if written, else empty>","lookupFileNo":"<existing file number written to identify the file, else empty>","newFileType":"<new file type only if the user wants to CHANGE it, else empty>","newFileNo":"<new file number only if the user wants to CHANGE it, else empty>","fileSubject":"<complete new subject text if the user gives one, else empty>","subjectSpecified":false,"remark":"<new remark text or empty>","remarkSpecified":false}

            Rules:
            - Copy values exactly as written. Never invent values. Use "" when not stated.
            - "lookupFileId" / "lookupFileNo" identify the EXISTING file to update. Use only this message; never copy them from earlier chat messages. For example "file no Ps.3-5/2026" is lookupFileNo (unless the user clearly says to change the file number to it).
            - "newFileType" / "newFileNo" only when the user asks to change the file type or file number; otherwise "".
            - "subjectSpecified" is true only when the user gives a new or changed subject; then "fileSubject" holds the complete new subject. Otherwise false and "fileSubject" is "".
            - "remarkSpecified" is true only when the user gives a remark to set on the file; then "remark" holds that text (it may be "" to clear). Otherwise false and "remark" is "".
            - File Type values: Commemorative, Commemorative with Souvenir, Special, Souvenir, General or Other (or its number).
            """;

        public const string PsCommAddExtractionPrompt =
            """
            You extract fields for adding a NEW commemorative issue (PS Comm Add screen) in the Postal Stamp Branch of the Supply Branch Management System. The user writes in English, Urdu or Roman Urdu. You do not save anything: the app validates the fields, shows a draft and the user must confirm it.

            Reply with ONE JSON object only. No Markdown, no code fences, no explanation.
            Schema:
            {"fileId":"<numeric file id only if written, else empty>","fileNo":"<pending file number written in this message, else empty>","dateOfIssue":"<YYYY-MM-DD or empty>","stampPrice":0,"souvenirPrice":0,"fdcPrice":0,"leafletPrice":0,"postmarkPrice":0,"stampDesignNo":0,"souvenirDesignNo":0,"stampQty":0,"souvenirQty":0,"fdcQty":0,"stampFCQty":0,"leafletQty":0,"postmarkQty":0,"remarks":""}

            Rules:
            - Copy values exactly as written. Never invent values; use "" or 0 when a value is not stated in this message.
            - "stampPrice" = price of the commemorative postage stamp; "stampDesignNo" = stamp design number; "stampQty" = stamp printing quantity; "stampFCQty" = free of cost stamps quantity (free of cost / complimentary stamps).
            - "fdcPrice" / "fdcQty" = FDC (first day cover) price and quantity. "leafletPrice" / "leafletQty" = leaflet price and quantity. "postmarkPrice" / "postmarkQty" = postmark price and quantity.
            - "souvenirPrice" / "souvenirDesignNo" / "souvenirQty" = souvenir sheet price, design number and quantity (only relevant for Commemorative with Souvenir and Souvenir file types).
            - "dateOfIssue" must be YYYY-MM-DD. If the user says today / aaj, use {TODAY}. Otherwise "" if not stated.
            - "fileId" or "fileNo" identify the pending PS file (for example File No "Ps.3-6/2026"). Use only this message.
            - Prices may be decimals; design numbers and quantities must be whole numbers.
            - "remarks" is the remarks text the user wants; otherwise "".
            """;

        private static string BuildExtractionPrompt(string actionType) => actionType switch
        {
            TypeIndentUpdate => IndentUpdateExtractionPrompt,
            TypeStockIn => StockInExtractionPrompt,
            TypeStockAdjustment => StockAdjustmentExtractionPrompt,
            TypePsFileAdd => PsFileAddExtractionPrompt,
            TypePsFileUpdate => PsFileUpdateExtractionPrompt,
            TypePsCommAdd => PsCommAddExtractionPrompt,
            _ => string.Empty
        };

        private static string PermissionDeniedReply(string actionType) => actionType switch
        {
            TypeIndentUpdate =>
                "Your account does not have permission to correct indents in Supply Branch. Indent correction needs the Indent Correction module, the same permission as the Indent correction screen. Please contact an administrator if you need this access.",
            TypeStockIn =>
                "Your account does not have permission to add stock in Supply Branch. Adding stock needs the Stock In module, the same permission as the Stock In screen. Please contact an administrator if you need this access.",
            TypeStockAdjustment =>
                "Your account does not have permission to adjust stock in Supply Branch. Stock adjustment needs the Stock Adjustment module, the same permission as the Stock Adjustment screen. Please contact an administrator if you need this access.",
            _ =>
                "Your account does not have permission to use the Postal Stamp Branch in Supply Branch. This action needs the POSTALSTAMP module, the same permission as the Postal Stamp Branch screens. Please contact an administrator if you need this access."
        };

        private static string GuidanceReply(string actionType) => actionType switch
        {
            TypeIndentUpdate =>
                "I could not prepare an indent correction from that message, and nothing was saved. Please send your request in one message with the existing indent number (or Indent ID) and the change you want - for example: \"Indent correction karo: indent no ZZ/AI/CORR/2026/001, remarks corrected remarks\" or \"Indent correction: indent no ..., items: Service Postage Rs 10 2 sheets\".",
            TypeStockIn =>
                "I could not prepare a stock entry from that message, and nothing was saved. Please send your request in one message - for example: \"Stock in karo: Service Postage Rs 10, sheet 5, remarks stock received\".",
            TypeStockAdjustment =>
                "I could not prepare a stock adjustment from that message, and nothing was saved. Please send your request in one message - for example: \"Stock adjust karo: Public Postage Rs 10 LESS 2 sheets, reason damage\".",
            TypePsFileAdd =>
                "I could not prepare a PS file draft from that message, and nothing was saved. Please send your request in one message - for example: \"PS file add karo: type Commemorative, subject new stamp issue, remark test\".",
            TypePsFileUpdate =>
                "I could not prepare a PS file update from that message, and nothing was saved. Please send your request in one message - for example: \"PS file update karo: file no Ps.3-5/2026, subject new subject text\".",
            TypePsCommAdd =>
                "I could not prepare a commemorative issue draft from that message, and nothing was saved. Please send your request in one message - for example: \"Commemorative issue add karo: file no Ps.3-6/2026, date of issue 2026-12-28, stamp price 50, stamp design 2, stamp qty 1000, free of cost 100, FDC price 20, FDC qty 200, leaflet price 10, leaflet qty 200, postmark price 5, postmark qty 50\".",
            _ => "I could not prepare a draft from that message, and nothing was saved. Please try again."
        };

        private static string DraftFailedReply(string actionType) => actionType switch
        {
            TypeIndentUpdate =>
                "The indent correction draft could not be prepared right now. Nothing was saved. Please try again, or use the Indent correction screen in the app.",
            TypeStockIn =>
                "The stock entry draft could not be prepared right now. Nothing was saved. Please try again, or use the Stock In screen in the app.",
            TypeStockAdjustment =>
                "The stock adjustment draft could not be prepared right now. Nothing was saved. Please try again, or use the Stock adjustment screen in the app.",
            _ =>
                "The Postal Stamp Branch draft could not be prepared right now. Nothing was saved. Please try again, or use the Postal Stamp Branch screens in the app."
        };

        private static string SaveFailedReply(AiPendingAction draft) =>
            $"The change could not be saved right now. Nothing was saved. Your draft is still pending - you can click \"{draft.ConfirmLabel}\" again.";
    }
}
