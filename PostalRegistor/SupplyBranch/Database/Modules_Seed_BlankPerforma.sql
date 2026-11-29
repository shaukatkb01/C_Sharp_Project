/* =============================================================
   Dashboard ke "Blank Performa" quick action ke liye module.
   Baqi dashboard buttons pehle se maujood modules use karte hain:
     New Indent       -> INDENTENTRYER
     Generate Draft   -> SUPPLYSEARCH
     Draft Supplies   -> DRAFTSEARCH
     Reports          -> GENERALREPORT
     Stock Balance    -> STOCKBALANCE
   Ye script dobara chalane par duplicate row nahi banti.
   ============================================================= */

IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'BLANKPERFORMA')
BEGIN
    INSERT INTO dbo.SystemModules
        (ModuleCode, ModuleName, SortOrder, IsActive, CreatedDate)
    VALUES
        ('BLANKPERFORMA', 'Blank Performa', 4, 1, GETDATE());
END
GO
