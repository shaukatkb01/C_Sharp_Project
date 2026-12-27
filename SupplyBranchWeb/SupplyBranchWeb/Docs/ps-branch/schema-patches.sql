-- PS Branch merge: schema patches required by the converted WinForms Postal Stamp modules.
-- Target: SupplyDB (existing ConnectionStrings:DefaultConnection). Safe to re-run.

-- 1) Comm Details (Form1 / IssueCorrection / SearchComm) reference dbo.StampImage,
--    but the table exists in neither PSDB nor SupplyDB. Shape inferred from the legacy SQL:
--    keyed by CommStamp.IssueNo (text), stores stamp & souvenir image paths.
IF OBJECT_ID(N'dbo.StampImage', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.StampImage
    (
        IssueNo           nvarchar(100) NOT NULL,
        StampImagePath    nvarchar(500) NULL,
        SouvenirImagePath nvarchar(500) NULL,
        CONSTRAINT PK_StampImage PRIMARY KEY (IssueNo)
    );
END
GO

-- 2) Design.DesignRemark is nchar(20) in SupplyDB (nchar(10) in PSDB) while Form1 writes the
--    full remarks box into it. Widen to match CommStamp.Remarks (nvarchar(1000)).
IF EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.Design') AND name = N'DesignRemark'
      AND (TYPE_NAME(system_type_id) <> N'nvarchar' OR max_length < 2000)
)
BEGIN
    ALTER TABLE dbo.Design ALTER COLUMN DesignRemark nvarchar(1000) NULL;
END
GO

-- ============================================================================
-- Optional / DBA-reviewed patches for the Address Book, Administration & Items
-- group (Docs/ps-branch/05-address-admin-items.md section 7.6.2).
-- NONE of these is applied automatically at application startup. Review and run
-- them manually on the target database (verify on Azure first). Each block is
-- guarded and safe to re-run.
-- ============================================================================

-- 3a) (Optional, preferred if DDL is allowed) DispatchType.ID -> IDENTITY.
--     SupplyDB dbo.DispatchType.ID is a tinyint PK without IDENTITY or default,
--     so the legacy INSERT failed (SQL 515). The web app allocates ID = MAX(ID)+1
--     inside a locked transaction when ID is not identity, so the screen works
--     with or without this patch (identical behaviour, no FK references the table).
--     Existing IDs 1-6 and their stored text (including trailing spaces) are kept.
IF NOT EXISTS (SELECT 1 FROM sys.identity_columns
               WHERE object_id = OBJECT_ID(N'dbo.DispatchType') AND name = N'ID')
BEGIN
    SET XACT_ABORT ON;
    BEGIN TRY
        BEGIN TRANSACTION;

        CREATE TABLE dbo.DispatchType_new (
            ID           TINYINT       IDENTITY(1,1) NOT NULL,
            DispatchType NVARCHAR(50)  NOT NULL,
            Remarks      NVARCHAR(500) NULL,
            CONSTRAINT PK_DispatchType PRIMARY KEY (ID)
        );

        SET IDENTITY_INSERT dbo.DispatchType_new ON;
        INSERT INTO dbo.DispatchType_new (ID, DispatchType, Remarks)
        SELECT ID, DispatchType, Remarks FROM dbo.DispatchType;
        SET IDENTITY_INSERT dbo.DispatchType_new OFF;

        DROP TABLE dbo.DispatchType;
        EXEC sp_rename N'dbo.DispatchType_new', N'DispatchType';

        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH
END
GO

-- 3b) SignatureAuthority dedupe + primary key (recommended before enabling the screen).
--     Legacy/SupplyDB has duplicate Id rows (local mirror: IDs 1-4 twice, identical pairs)
--     and no PK, so UPDATE/DELETE by Id affected two rows. Pre-check (read-only):
--       SELECT Id, COUNT(*) AS Copies FROM dbo.SignatureAuthority GROUP BY Id HAVING COUNT(*) > 1;
--     Do not run if the business says duplicate rows are meaningful.
BEGIN
    SET XACT_ABORT ON;
    BEGIN TRY
        BEGIN TRANSACTION;

        ;WITH Ranked AS (
            SELECT *,
                   ROW_NUMBER() OVER (PARTITION BY Id
                                      ORDER BY SignatureAuthority, Name, Remark) AS rn
            FROM dbo.SignatureAuthority
        )
        DELETE FROM Ranked WHERE rn > 1;

        IF NOT EXISTS (SELECT 1 FROM sys.indexes
                       WHERE object_id = OBJECT_ID(N'dbo.SignatureAuthority') AND is_primary_key = 1)
        BEGIN
            ALTER TABLE dbo.SignatureAuthority
                ADD CONSTRAINT PK_SignatureAuthority PRIMARY KEY (Id);
        END

        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH
END
GO

-- 3c) AcknowldeType is NOT patched here: no form in this group writes it and
--     PendingInvoice.AcknowledgeStatus has an FK to it. Keep IDs 1-3 stable.

-- 3d) (Optional, consistency only) ToDoList primary key + legacy defaults.
--     Home supplies all values explicitly; verify no duplicate TaskID before adding the PK.
IF NOT EXISTS (SELECT 1 FROM sys.indexes
               WHERE object_id = OBJECT_ID(N'dbo.ToDoList') AND is_primary_key = 1)
BEGIN
    ALTER TABLE dbo.ToDoList
        ADD CONSTRAINT PK_ToDoList PRIMARY KEY (TaskID);
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc
               JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
               WHERE dc.parent_object_id = OBJECT_ID(N'dbo.ToDoList') AND c.name = N'IsCompleted')
BEGIN
    ALTER TABLE dbo.ToDoList ADD CONSTRAINT DF_ToDoList_IsCompleted DEFAULT (0) FOR IsCompleted;
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc
               JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
               WHERE dc.parent_object_id = OBJECT_ID(N'dbo.ToDoList') AND c.name = N'Priority')
BEGIN
    ALTER TABLE dbo.ToDoList ADD CONSTRAINT DF_ToDoList_Priority DEFAULT (2) FOR Priority;
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc
               JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
               WHERE dc.parent_object_id = OBJECT_ID(N'dbo.ToDoList') AND c.name = N'CreatedDate')
BEGIN
    ALTER TABLE dbo.ToDoList ADD CONSTRAINT DF_ToDoList_CreatedDate DEFAULT (GETDATE()) FOR CreatedDate;
END
GO

-- 3e) (Safety) UserModuleAccess.UpdatedDate default guard.
--     ModuleDAL.SaveUserModulePermissions does not list the column, so inserts rely on this default.
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc
               JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
               WHERE dc.parent_object_id = OBJECT_ID(N'dbo.UserModuleAccess') AND c.name = N'UpdatedDate')
BEGIN
    ALTER TABLE dbo.UserModuleAccess
        ADD CONSTRAINT DF_UserModuleAccess_UpdatedDate DEFAULT (GETDATE()) FOR UpdatedDate;
END
GO
