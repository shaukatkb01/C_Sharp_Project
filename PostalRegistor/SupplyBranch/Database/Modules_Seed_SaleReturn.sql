/* =============================================================
   Sale Return module ko SystemModules me add karta hai.
   Ye row User Permissions checklist me "Sale Return" ke roop me
   show hoti hai. Script dobara chalane par duplicate nahi banti.
   ============================================================= */

IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SALERETURN')
BEGIN
    INSERT INTO dbo.SystemModules
        (ModuleCode, ModuleName, SortOrder, IsActive, CreatedDate)
    VALUES
        ('SALERETURN', 'Sale Return', 4, 1, GETDATE());
END
GO
