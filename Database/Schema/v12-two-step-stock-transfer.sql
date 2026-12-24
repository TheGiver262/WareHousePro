-- Schema Version 12: Two-Step Stock Transfer Workflow and Warehouse Assignment
IF COL_LENGTH(N'dbo.Warehouse', N'Kind') IS NULL
BEGIN
    ALTER TABLE dbo.Warehouse ADD Kind NVARCHAR(32) NOT NULL CONSTRAINT DF_Warehouse_Kind DEFAULT (N'Physical');
END;

IF COL_LENGTH(N'dbo.Warehouse', N'ParentWarehouseId') IS NULL
BEGIN
    ALTER TABLE dbo.Warehouse ADD ParentWarehouseId INT NULL;
END;

-- Compile dependent SQL only after the new Warehouse columns exist in this batch.
EXEC(N'
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N''dbo.Warehouse'') AND name = N''CK_Warehouse_Kind'')
BEGIN
    ALTER TABLE dbo.Warehouse WITH CHECK ADD CONSTRAINT CK_Warehouse_Kind CHECK (Kind IN (N''Physical'', N''InTransit'', N''DefectiveArea''));
    ALTER TABLE dbo.Warehouse CHECK CONSTRAINT CK_Warehouse_Kind;
END;

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID(N''dbo.Warehouse'') AND name = N''FK_Warehouse_ParentWarehouse'')
BEGIN
    ALTER TABLE dbo.Warehouse WITH CHECK ADD CONSTRAINT FK_Warehouse_ParentWarehouse FOREIGN KEY (ParentWarehouseId) REFERENCES dbo.Warehouse(Id);
    ALTER TABLE dbo.Warehouse CHECK CONSTRAINT FK_Warehouse_ParentWarehouse;
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N''dbo.Warehouse'') AND name = N''UX_Warehouse_OneInTransit'')
BEGIN
    CREATE UNIQUE INDEX UX_Warehouse_OneInTransit ON dbo.Warehouse(Kind) WHERE Kind = N''InTransit'';
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N''dbo.Warehouse'') AND name = N''UX_Warehouse_DefectiveArea_Parent'')
BEGIN
    CREATE UNIQUE INDEX UX_Warehouse_DefectiveArea_Parent ON dbo.Warehouse(ParentWarehouseId, Kind) WHERE Kind = N''DefectiveArea'';
END;

-- Seed system InTransit warehouse
IF NOT EXISTS (SELECT 1 FROM dbo.Warehouse WHERE Kind = N''InTransit'')
BEGIN
    INSERT INTO dbo.Warehouse (WarehouseCode, DisplayName, IsDefault, IsActive, Kind)
    VALUES (N''SYS_IN_TRANSIT'', N''Hàng đang chuyển'', 0, 1, N''InTransit'');
END;

-- Seed DefectiveArea for each physical warehouse
INSERT INTO dbo.Warehouse (WarehouseCode, DisplayName, IsDefault, IsActive, Kind, ParentWarehouseId)
SELECT LEFT(N''DEF_'' + w.WarehouseCode, 50), N''Khu hàng lỗi - '' + w.DisplayName, 0, 1, N''DefectiveArea'', w.Id
FROM dbo.Warehouse AS w
WHERE w.Kind = N''Physical''
  AND NOT EXISTS (
      SELECT 1 FROM dbo.Warehouse AS d
      WHERE d.Kind = N''DefectiveArea'' AND d.ParentWarehouseId = w.Id
  )
  AND NOT EXISTS (
      SELECT 1 FROM dbo.Warehouse AS c
      WHERE c.WarehouseCode = LEFT(N''DEF_'' + w.WarehouseCode, 50)
  );
');

-- Create AppUserWarehouse
IF OBJECT_ID(N'dbo.AppUserWarehouse', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AppUserWarehouse
    (
        AppUserId INT NOT NULL,
        WarehouseId INT NOT NULL,
        IsActive BIT NOT NULL CONSTRAINT DF_AppUserWarehouse_IsActive DEFAULT (1),
        CreatedBy INT NOT NULL,
        CreatedAt DATETIME2(0) NOT NULL CONSTRAINT DF_AppUserWarehouse_CreatedAt DEFAULT (SYSUTCDATETIME()),
        UpdatedBy INT NULL,
        UpdatedAt DATETIME2(0) NULL,
        RowVersion ROWVERSION NOT NULL,
        CONSTRAINT PK_AppUserWarehouse PRIMARY KEY (AppUserId, WarehouseId),
        CONSTRAINT FK_AppUserWarehouse_User FOREIGN KEY (AppUserId) REFERENCES dbo.AppUser(Id),
        CONSTRAINT FK_AppUserWarehouse_Warehouse FOREIGN KEY (WarehouseId) REFERENCES dbo.Warehouse(Id),
        CONSTRAINT FK_AppUserWarehouse_CreatedBy FOREIGN KEY (CreatedBy) REFERENCES dbo.AppUser(Id),
        CONSTRAINT FK_AppUserWarehouse_UpdatedBy FOREIGN KEY (UpdatedBy) REFERENCES dbo.AppUser(Id)
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.AppUserWarehouse') AND name = N'IX_AppUserWarehouse_WarehouseId')
BEGIN
    CREATE NONCLUSTERED INDEX IX_AppUserWarehouse_WarehouseId ON dbo.AppUserWarehouse(WarehouseId);
END;

-- Extend StockTransfer table columns
IF COL_LENGTH(N'dbo.StockTransfer', N'TransporterUserId') IS NULL
    ALTER TABLE dbo.StockTransfer ADD TransporterUserId INT NULL;
IF COL_LENGTH(N'dbo.StockTransfer', N'TransporterPhone') IS NULL
    ALTER TABLE dbo.StockTransfer ADD TransporterPhone NVARCHAR(30) NULL;
IF COL_LENGTH(N'dbo.StockTransfer', N'ExpectedArrivalAt') IS NULL
    ALTER TABLE dbo.StockTransfer ADD ExpectedArrivalAt DATETIME2(0) NULL;
IF COL_LENGTH(N'dbo.StockTransfer', N'SourceHandedOverBy') IS NULL
    ALTER TABLE dbo.StockTransfer ADD SourceHandedOverBy INT NULL;
IF COL_LENGTH(N'dbo.StockTransfer', N'SourceHandedOverAt') IS NULL
    ALTER TABLE dbo.StockTransfer ADD SourceHandedOverAt DATETIME2(0) NULL;
IF COL_LENGTH(N'dbo.StockTransfer', N'CarrierAcceptedBy') IS NULL
    ALTER TABLE dbo.StockTransfer ADD CarrierAcceptedBy INT NULL;
IF COL_LENGTH(N'dbo.StockTransfer', N'CarrierAcceptedAt') IS NULL
    ALTER TABLE dbo.StockTransfer ADD CarrierAcceptedAt DATETIME2(0) NULL;
IF COL_LENGTH(N'dbo.StockTransfer', N'CompletedAt') IS NULL
    ALTER TABLE dbo.StockTransfer ADD CompletedAt DATETIME2(0) NULL;
IF COL_LENGTH(N'dbo.StockTransfer', N'RejectedBy') IS NULL
    ALTER TABLE dbo.StockTransfer ADD RejectedBy INT NULL;
IF COL_LENGTH(N'dbo.StockTransfer', N'RejectedAt') IS NULL
    ALTER TABLE dbo.StockTransfer ADD RejectedAt DATETIME2(0) NULL;
IF COL_LENGTH(N'dbo.StockTransfer', N'RejectionReason') IS NULL
    ALTER TABLE dbo.StockTransfer ADD RejectionReason NVARCHAR(500) NULL;
IF COL_LENGTH(N'dbo.StockTransfer', N'CancelledBy') IS NULL
    ALTER TABLE dbo.StockTransfer ADD CancelledBy INT NULL;
IF COL_LENGTH(N'dbo.StockTransfer', N'CancelledAt') IS NULL
    ALTER TABLE dbo.StockTransfer ADD CancelledAt DATETIME2(0) NULL;
IF COL_LENGTH(N'dbo.StockTransfer', N'CancellationReason') IS NULL
    ALTER TABLE dbo.StockTransfer ADD CancellationReason NVARCHAR(500) NULL;
IF COL_LENGTH(N'dbo.StockTransfer', N'ReturnRequestedBy') IS NULL
    ALTER TABLE dbo.StockTransfer ADD ReturnRequestedBy INT NULL;
IF COL_LENGTH(N'dbo.StockTransfer', N'ReturnRequestedAt') IS NULL
    ALTER TABLE dbo.StockTransfer ADD ReturnRequestedAt DATETIME2(0) NULL;
IF COL_LENGTH(N'dbo.StockTransfer', N'ReturnReason') IS NULL
    ALTER TABLE dbo.StockTransfer ADD ReturnReason NVARCHAR(500) NULL;
IF COL_LENGTH(N'dbo.StockTransfer', N'ReturnedBy') IS NULL
    ALTER TABLE dbo.StockTransfer ADD ReturnedBy INT NULL;
IF COL_LENGTH(N'dbo.StockTransfer', N'ReturnedAt') IS NULL
    ALTER TABLE dbo.StockTransfer ADD ReturnedAt DATETIME2(0) NULL;

-- Backfill historical Posted records to Completed and populate CompletedAt
IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.StockTransfer') AND name = N'CompletedAt')
BEGIN
    EXEC(N'
        UPDATE dbo.StockTransfer
        SET Status = ''Completed'',
            CompletedAt = COALESCE(CompletedAt, PostedAt, CreatedAt)
        WHERE Status = ''Posted'';

        UPDATE dbo.StockTransfer
        SET CompletedAt = PostedAt
        WHERE CompletedAt IS NULL AND PostedAt IS NOT NULL;
    ');
END;

-- Compile FK and index SQL only after the StockTransfer columns have been added.
EXEC(N'
-- Foreign keys on StockTransfer
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID(N''dbo.StockTransfer'') AND name = N''FK_StockTransfer_TransporterUser'')
    ALTER TABLE dbo.StockTransfer WITH CHECK ADD CONSTRAINT FK_StockTransfer_TransporterUser FOREIGN KEY (TransporterUserId) REFERENCES dbo.AppUser(Id);
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID(N''dbo.StockTransfer'') AND name = N''FK_StockTransfer_SourceHandedOverBy'')
    ALTER TABLE dbo.StockTransfer WITH CHECK ADD CONSTRAINT FK_StockTransfer_SourceHandedOverBy FOREIGN KEY (SourceHandedOverBy) REFERENCES dbo.AppUser(Id);
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID(N''dbo.StockTransfer'') AND name = N''FK_StockTransfer_CarrierAcceptedBy'')
    ALTER TABLE dbo.StockTransfer WITH CHECK ADD CONSTRAINT FK_StockTransfer_CarrierAcceptedBy FOREIGN KEY (CarrierAcceptedBy) REFERENCES dbo.AppUser(Id);
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID(N''dbo.StockTransfer'') AND name = N''FK_StockTransfer_Rejecter'')
    ALTER TABLE dbo.StockTransfer WITH CHECK ADD CONSTRAINT FK_StockTransfer_Rejecter FOREIGN KEY (RejectedBy) REFERENCES dbo.AppUser(Id);
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID(N''dbo.StockTransfer'') AND name = N''FK_StockTransfer_Canceller'')
    ALTER TABLE dbo.StockTransfer WITH CHECK ADD CONSTRAINT FK_StockTransfer_Canceller FOREIGN KEY (CancelledBy) REFERENCES dbo.AppUser(Id);
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID(N''dbo.StockTransfer'') AND name = N''FK_StockTransfer_ReturnRequestedBy'')
    ALTER TABLE dbo.StockTransfer WITH CHECK ADD CONSTRAINT FK_StockTransfer_ReturnRequestedBy FOREIGN KEY (ReturnRequestedBy) REFERENCES dbo.AppUser(Id);
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID(N''dbo.StockTransfer'') AND name = N''FK_StockTransfer_ReturnedBy'')
    ALTER TABLE dbo.StockTransfer WITH CHECK ADD CONSTRAINT FK_StockTransfer_ReturnedBy FOREIGN KEY (ReturnedBy) REFERENCES dbo.AppUser(Id);

ALTER TABLE dbo.StockTransfer WITH CHECK CHECK CONSTRAINT FK_StockTransfer_TransporterUser;
ALTER TABLE dbo.StockTransfer WITH CHECK CHECK CONSTRAINT FK_StockTransfer_SourceHandedOverBy;
ALTER TABLE dbo.StockTransfer WITH CHECK CHECK CONSTRAINT FK_StockTransfer_CarrierAcceptedBy;
ALTER TABLE dbo.StockTransfer WITH CHECK CHECK CONSTRAINT FK_StockTransfer_Rejecter;
ALTER TABLE dbo.StockTransfer WITH CHECK CHECK CONSTRAINT FK_StockTransfer_Canceller;
ALTER TABLE dbo.StockTransfer WITH CHECK CHECK CONSTRAINT FK_StockTransfer_ReturnRequestedBy;
ALTER TABLE dbo.StockTransfer WITH CHECK CHECK CONSTRAINT FK_StockTransfer_ReturnedBy;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N''dbo.StockTransfer'') AND name = N''IX_StockTransfer_FromWarehouseId'')
BEGIN
    CREATE NONCLUSTERED INDEX IX_StockTransfer_FromWarehouseId ON dbo.StockTransfer(FromWarehouseId);
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N''dbo.StockTransfer'') AND name = N''IX_StockTransfer_ToWarehouseId'')
BEGIN
    CREATE NONCLUSTERED INDEX IX_StockTransfer_ToWarehouseId ON dbo.StockTransfer(ToWarehouseId);
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N''dbo.StockTransfer'') AND name = N''IX_StockTransfer_TransporterUserId'')
BEGIN
    CREATE NONCLUSTERED INDEX IX_StockTransfer_TransporterUserId ON dbo.StockTransfer(TransporterUserId) WHERE TransporterUserId IS NOT NULL;
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N''dbo.StockTransfer'') AND name = N''IX_StockTransfer_Status_TransferDate'')
BEGIN
    CREATE NONCLUSTERED INDEX IX_StockTransfer_Status_TransferDate ON dbo.StockTransfer(Status, TransferDate);
END;
');

-- Create StockTransferLineSerial
IF OBJECT_ID(N'dbo.StockTransferLineSerial', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.StockTransferLineSerial
    (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_StockTransferLineSerial PRIMARY KEY,
        StockTransferLineId INT NOT NULL,
        ProductSerialId INT NOT NULL,
        CONSTRAINT FK_StockTransferLineSerial_Line FOREIGN KEY (StockTransferLineId) REFERENCES dbo.StockTransferLine(Id),
        CONSTRAINT FK_StockTransferLineSerial_Serial FOREIGN KEY (ProductSerialId) REFERENCES dbo.ProductSerial(Id),
        CONSTRAINT UX_StockTransferLineSerial UNIQUE (StockTransferLineId, ProductSerialId)
    );
END;

-- Backfill StockTransferLineSerial from legacy ProductSerial.StockTransferLineId
INSERT INTO dbo.StockTransferLineSerial (StockTransferLineId, ProductSerialId)
SELECT ps.StockTransferLineId, ps.Id
FROM dbo.ProductSerial AS ps
INNER JOIN dbo.StockTransferLine AS stl ON stl.Id = ps.StockTransferLineId
WHERE ps.StockTransferLineId IS NOT NULL
  AND NOT EXISTS (
      SELECT 1 FROM dbo.StockTransferLineSerial AS stls
      WHERE stls.StockTransferLineId = ps.StockTransferLineId AND stls.ProductSerialId = ps.Id
  );

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.StockTransferLineSerial') AND name = N'IX_StockTransferLineSerial_ProductSerialId')
BEGIN
    CREATE NONCLUSTERED INDEX IX_StockTransferLineSerial_ProductSerialId ON dbo.StockTransferLineSerial(ProductSerialId);
END;

-- Create StockTransferReceipt
IF OBJECT_ID(N'dbo.StockTransferReceipt', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.StockTransferReceipt
    (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_StockTransferReceipt PRIMARY KEY,
        StockTransferId INT NOT NULL,
        WarehouseId INT NOT NULL,
        ReceivedBy INT NOT NULL,
        ReceivedAt DATETIME2(0) NOT NULL,
        Notes NVARCHAR(500) NULL,
        OperationId UNIQUEIDENTIFIER NULL,
        RowVersion ROWVERSION NOT NULL,
        CONSTRAINT FK_StockTransferReceipt_Transfer FOREIGN KEY (StockTransferId) REFERENCES dbo.StockTransfer(Id),
        CONSTRAINT FK_StockTransferReceipt_Warehouse FOREIGN KEY (WarehouseId) REFERENCES dbo.Warehouse(Id),
        CONSTRAINT FK_StockTransferReceipt_Receiver FOREIGN KEY (ReceivedBy) REFERENCES dbo.AppUser(Id)
    );
END;

IF COL_LENGTH(N'dbo.StockTransferReceipt', N'OperationId') IS NULL
    ALTER TABLE dbo.StockTransferReceipt ADD OperationId UNIQUEIDENTIFIER NULL;

-- Compile indexes only after OperationId is available on legacy receipt tables.
EXEC(N'
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N''dbo.StockTransferReceipt'') AND name = N''UX_StockTransferReceipt_OperationId'')
BEGIN
    CREATE UNIQUE INDEX UX_StockTransferReceipt_OperationId ON dbo.StockTransferReceipt(OperationId) WHERE OperationId IS NOT NULL;
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N''dbo.StockTransferReceipt'') AND name = N''IX_StockTransferReceipt_StockTransferId'')
BEGIN
    CREATE NONCLUSTERED INDEX IX_StockTransferReceipt_StockTransferId ON dbo.StockTransferReceipt(StockTransferId);
END;
');

-- Create StockTransferReceiptLine
IF OBJECT_ID(N'dbo.StockTransferReceiptLine', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.StockTransferReceiptLine
    (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_StockTransferReceiptLine PRIMARY KEY,
        StockTransferReceiptId INT NOT NULL,
        StockTransferLineId INT NOT NULL,
        BaseQuantity DECIMAL(18,2) NOT NULL,
        CONSTRAINT CK_StockTransferReceiptLine_Quantity CHECK (BaseQuantity > 0),
        CONSTRAINT FK_StockTransferReceiptLine_Receipt FOREIGN KEY (StockTransferReceiptId) REFERENCES dbo.StockTransferReceipt(Id),
        CONSTRAINT FK_StockTransferReceiptLine_TransferLine FOREIGN KEY (StockTransferLineId) REFERENCES dbo.StockTransferLine(Id)
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.StockTransferReceiptLine') AND name = N'IX_StockTransferReceiptLine_ReceiptId')
BEGIN
    CREATE NONCLUSTERED INDEX IX_StockTransferReceiptLine_ReceiptId ON dbo.StockTransferReceiptLine(StockTransferReceiptId);
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.StockTransferReceiptLine') AND name = N'IX_StockTransferReceiptLine_TransferLineId')
BEGIN
    CREATE NONCLUSTERED INDEX IX_StockTransferReceiptLine_TransferLineId ON dbo.StockTransferReceiptLine(StockTransferLineId);
END;

-- Create StockTransferReceiptSerial
IF OBJECT_ID(N'dbo.StockTransferReceiptSerial', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.StockTransferReceiptSerial
    (
        StockTransferReceiptLineId INT NOT NULL,
        StockTransferLineSerialId INT NOT NULL,
        CONSTRAINT PK_StockTransferReceiptSerial PRIMARY KEY (StockTransferReceiptLineId, StockTransferLineSerialId),
        CONSTRAINT UX_StockTransferReceiptSerial_LineSerial UNIQUE (StockTransferLineSerialId),
        CONSTRAINT FK_StockTransferReceiptSerial_ReceiptLine FOREIGN KEY (StockTransferReceiptLineId) REFERENCES dbo.StockTransferReceiptLine(Id),
        CONSTRAINT FK_StockTransferReceiptSerial_LineSerial FOREIGN KEY (StockTransferLineSerialId) REFERENCES dbo.StockTransferLineSerial(Id)
    );
END;

-- Create StockTransferIncident
IF OBJECT_ID(N'dbo.StockTransferIncident', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.StockTransferIncident
    (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_StockTransferIncident PRIMARY KEY,
        StockTransferId INT NOT NULL,
        [Type] NVARCHAR(20) NOT NULL,
        [Status] NVARCHAR(20) NOT NULL,
        ReportedTransporterUserId INT NOT NULL,
        RecordedByUserId INT NOT NULL,
        OccurredAt DATETIME2(0) NOT NULL,
        RecordedAt DATETIME2(0) NOT NULL,
        Description NVARCHAR(2000) NOT NULL,
        ApprovedBy INT NULL,
        ApprovedAt DATETIME2(0) NULL,
        RejectedBy INT NULL,
        RejectedAt DATETIME2(0) NULL,
        RejectionReason NVARCHAR(500) NULL,
        OperationId UNIQUEIDENTIFIER NULL,
        RowVersion ROWVERSION NOT NULL,
        CONSTRAINT CK_StockTransferIncident_Type CHECK ([Type] IN (N'Lost', N'Damaged')),
        CONSTRAINT CK_StockTransferIncident_Status CHECK ([Status] IN (N'Pending', N'Approved', N'Rejected')),
        CONSTRAINT FK_StockTransferIncident_Transfer FOREIGN KEY (StockTransferId) REFERENCES dbo.StockTransfer(Id),
        CONSTRAINT FK_StockTransferIncident_Reporter FOREIGN KEY (ReportedTransporterUserId) REFERENCES dbo.AppUser(Id),
        CONSTRAINT FK_StockTransferIncident_Recorder FOREIGN KEY (RecordedByUserId) REFERENCES dbo.AppUser(Id),
        CONSTRAINT FK_StockTransferIncident_Approver FOREIGN KEY (ApprovedBy) REFERENCES dbo.AppUser(Id),
        CONSTRAINT FK_StockTransferIncident_Rejecter FOREIGN KEY (RejectedBy) REFERENCES dbo.AppUser(Id)
    );
END;

IF COL_LENGTH(N'dbo.StockTransferIncident', N'OperationId') IS NULL
    ALTER TABLE dbo.StockTransferIncident ADD OperationId UNIQUEIDENTIFIER NULL;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.StockTransferIncident') AND name = N'UX_StockTransferIncident_OperationId')
BEGIN
    CREATE UNIQUE INDEX UX_StockTransferIncident_OperationId ON dbo.StockTransferIncident(OperationId) WHERE OperationId IS NOT NULL;
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.StockTransferIncident') AND name = N'IX_StockTransferIncident_TransferId_Status')
BEGIN
    CREATE NONCLUSTERED INDEX IX_StockTransferIncident_TransferId_Status ON dbo.StockTransferIncident(StockTransferId, Status);
END;

-- Create StockTransferIncidentLine
IF OBJECT_ID(N'dbo.StockTransferIncidentLine', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.StockTransferIncidentLine
    (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_StockTransferIncidentLine PRIMARY KEY,
        StockTransferIncidentId INT NOT NULL,
        StockTransferLineId INT NOT NULL,
        BaseQuantity DECIMAL(18,2) NOT NULL,
        CONSTRAINT CK_StockTransferIncidentLine_Quantity CHECK (BaseQuantity > 0),
        CONSTRAINT FK_StockTransferIncidentLine_Incident FOREIGN KEY (StockTransferIncidentId) REFERENCES dbo.StockTransferIncident(Id),
        CONSTRAINT FK_StockTransferIncidentLine_TransferLine FOREIGN KEY (StockTransferLineId) REFERENCES dbo.StockTransferLine(Id)
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.StockTransferIncidentLine') AND name = N'IX_StockTransferIncidentLine_IncidentId')
BEGIN
    CREATE NONCLUSTERED INDEX IX_StockTransferIncidentLine_IncidentId ON dbo.StockTransferIncidentLine(StockTransferIncidentId);
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.StockTransferIncidentLine') AND name = N'IX_StockTransferIncidentLine_TransferLineId')
BEGIN
    CREATE NONCLUSTERED INDEX IX_StockTransferIncidentLine_TransferLineId ON dbo.StockTransferIncidentLine(StockTransferLineId);
END;

-- Create StockTransferIncidentSerial
IF OBJECT_ID(N'dbo.StockTransferIncidentSerial', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.StockTransferIncidentSerial
    (
        StockTransferIncidentLineId INT NOT NULL,
        StockTransferLineSerialId INT NOT NULL,
        CONSTRAINT PK_StockTransferIncidentSerial PRIMARY KEY (StockTransferIncidentLineId, StockTransferLineSerialId),
        CONSTRAINT FK_StockTransferIncidentSerial_IncidentLine FOREIGN KEY (StockTransferIncidentLineId) REFERENCES dbo.StockTransferIncidentLine(Id),
        CONSTRAINT FK_StockTransferIncidentSerial_LineSerial FOREIGN KEY (StockTransferLineSerialId) REFERENCES dbo.StockTransferLineSerial(Id)
    );
END;

-- Create StockTransferIncidentAttachment
IF OBJECT_ID(N'dbo.StockTransferIncidentAttachment', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.StockTransferIncidentAttachment
    (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_StockTransferIncidentAttachment PRIMARY KEY,
        StockTransferIncidentId INT NOT NULL,
        FileName NVARCHAR(255) NOT NULL,
        MediaType NVARCHAR(64) NOT NULL,
        ByteLength BIGINT NOT NULL,
        Sha256 NCHAR(64) NOT NULL,
        Content VARBINARY(MAX) NOT NULL,
        UploadedBy INT NOT NULL,
        UploadedAt DATETIME2(0) NOT NULL,
        CONSTRAINT CK_StockTransferIncidentAttachment_Length CHECK (ByteLength > 0 AND ByteLength <= 5242880),
        CONSTRAINT FK_StockTransferIncidentAttachment_Incident FOREIGN KEY (StockTransferIncidentId) REFERENCES dbo.StockTransferIncident(Id),
        CONSTRAINT FK_StockTransferIncidentAttachment_Uploader FOREIGN KEY (UploadedBy) REFERENCES dbo.AppUser(Id)
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.StockTransferIncidentAttachment') AND name = N'IX_StockTransferIncidentAttachment_IncidentId')
BEGIN
    CREATE NONCLUSTERED INDEX IX_StockTransferIncidentAttachment_IncidentId ON dbo.StockTransferIncidentAttachment(StockTransferIncidentId);
END;

-- Create StockTransferOperation
IF OBJECT_ID(N'dbo.StockTransferOperation', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.StockTransferOperation
    (
        OperationId UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_StockTransferOperation PRIMARY KEY,
        ActionCode NVARCHAR(64) NOT NULL,
        EntityId INT NOT NULL,
        PayloadFingerprint NVARCHAR(128) NULL,
        ResultJson NVARCHAR(MAX) NULL,
        RowVersion VARBINARY(8) NULL,
        PerformedBy INT NOT NULL,
        PerformedAt DATETIME2(0) NOT NULL CONSTRAINT DF_StockTransferOperation_PerformedAt DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_StockTransferOperation_User FOREIGN KEY (PerformedBy) REFERENCES dbo.AppUser(Id)
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.StockTransferOperation') AND name = N'IX_StockTransferOperation_Entity')
BEGIN
    CREATE NONCLUSTERED INDEX IX_StockTransferOperation_Entity ON dbo.StockTransferOperation(ActionCode, EntityId);
END;

-- Update Schema Version to 12
IF OBJECT_ID(N'dbo.__WareProSchemaVersion', N'U') IS NOT NULL
BEGIN
    IF EXISTS (SELECT 1 FROM dbo.__WareProSchemaVersion WHERE [Id] = 1)
    BEGIN
        UPDATE dbo.__WareProSchemaVersion
        SET [Version] = 12,
            [UpdatedAt] = SYSUTCDATETIME()
        WHERE [Id] = 1;
    END;
    ELSE
    BEGIN
        INSERT INTO dbo.__WareProSchemaVersion ([Id], [Version], [MinimumClientVersion], [UpdatedAt])
        VALUES (1, 12, N'1.2.0', SYSUTCDATETIME());
    END;
END;
