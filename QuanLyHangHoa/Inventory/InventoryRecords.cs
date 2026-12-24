using System;
using System.Collections.Generic;

namespace QuanLyHangHoa.Inventory;

public sealed record ProductSnapshot(int ProductId, bool IsSerialTracked);

public sealed record ProductSerialSnapshot(
    string SerialNumber,
    int ProductId,
    int? CurrentWarehouseId,
    SerialStatus Status,
    int? StockTransferLineId = null,
    int? StockInLineId = null);

public sealed record StockBalanceSnapshot(
    int ProductId,
    int WarehouseId,
    decimal OnHandQuantity,
    decimal AvailableQuantity,
    decimal ReservedQuantity);

public sealed record StockLedgerEntry(
    int DocumentId,
    string SourceDocumentType,
    int ProductId,
    int WarehouseId,
    StockLedgerDirection Direction,
    decimal Quantity,
    DateTime PostedAt,
    int PostedByUserId,
    int? ProductSerialId = null);

public sealed record AuditLogEntry(
    int DocumentId,
    AuditActionCode ActionCode,
    DateTime PerformedAt,
    int PerformedByUserId);

public sealed record PostStockInCommand(
    int DocumentId,
    int WarehouseId,
    StockInKind Kind,
    StockDocumentStatus Status,
    int ProductId,
    decimal Quantity,
    IReadOnlyCollection<string> SerialNumbers,
    int PostedByUserId,
    int? StockInLineId = null);

public sealed record PostStockOutCommand(
    int DocumentId,
    int WarehouseId,
    StockOutKind Kind,
    StockDocumentStatus Status,
    int ProductId,
    decimal Quantity,
    IReadOnlyCollection<string> SerialNumbers,
    int PostedByUserId);

public sealed record StockAdjustmentLineCommand(
    int ProductId,
    StockLedgerDirection Direction,
    decimal Quantity,
    IReadOnlyCollection<string> SerialNumbers);

public sealed record PostStockAdjustmentCommand(
    int DocumentId,
    StockDocumentStatus Status,
    string ReferenceDocumentCode,
    string Reason,
    IReadOnlyCollection<StockAdjustmentLineCommand> Lines,
    int PostedByUserId);

public sealed record ReserveStockTransferLineCommand(
    int ProductId,
    decimal Quantity,
    IReadOnlyCollection<string> SerialNumbers);

public sealed record ReserveStockTransferCommand(
    int DocumentId,
    int WarehouseId,
    IReadOnlyCollection<ReserveStockTransferLineCommand> Lines,
    int PerformedByUserId);

public sealed record ReleaseStockTransferReservationCommand(
    int DocumentId,
    int WarehouseId,
    IReadOnlyCollection<ReserveStockTransferLineCommand> Lines,
    int PerformedByUserId);

public sealed record PostStockTransferDispatchLineCommand(
    int ProductId,
    decimal Quantity,
    IReadOnlyCollection<string> SerialNumbers,
    int? StockTransferLineId = null);

public sealed record PostStockTransferDispatchCommand(
    int DocumentId,
    int FromWarehouseId,
    int InTransitWarehouseId,
    IReadOnlyCollection<PostStockTransferDispatchLineCommand> Lines,
    int PostedByUserId);

public sealed record PostStockTransferReceiptLineCommand(
    int ProductId,
    decimal Quantity,
    IReadOnlyCollection<string> SerialNumbers);

public sealed record PostStockTransferReceiptCommand(
    int DocumentId,
    int InTransitWarehouseId,
    int ToWarehouseId,
    IReadOnlyCollection<PostStockTransferReceiptLineCommand> Lines,
    int PostedByUserId);

public sealed record PostStockTransferIncidentLineCommand(
    int ProductId,
    decimal Quantity,
    IReadOnlyCollection<string> SerialNumbers);

public sealed record PostStockTransferIncidentCommand(
    int DocumentId,
    int InTransitWarehouseId,
    int? DefectiveWarehouseId,
    TransferIncidentType Type,
    IReadOnlyCollection<PostStockTransferIncidentLineCommand> Lines,
    int PostedByUserId);

public sealed record PostStockTransferReturnLineCommand(
    int ProductId,
    decimal Quantity,
    IReadOnlyCollection<string> SerialNumbers);

public sealed record PostStockTransferReturnCommand(
    int DocumentId,
    int InTransitWarehouseId,
    int SourceWarehouseId,
    IReadOnlyCollection<PostStockTransferReturnLineCommand> Lines,
    int PostedByUserId);

public sealed record SerialOptionItemDto(
    int Id,
    string SerialNumber);

public sealed record StockTransferLineExecutionSummaryDto(
    int StockTransferLineId,
    int ProductId,
    string ProductName,
    string UnitName,
    bool IsSerialTracked,
    decimal TotalBaseQuantity,
    decimal AlreadyReceivedQuantity,
    decimal ApprovedIncidentQuantity,
    decimal PendingIncidentQuantity,
    decimal RemainingInTransitQuantity,
    IReadOnlyList<SerialOptionItemDto> InTransitSerials);

public sealed record StockTransferExecutionSummaryDto(
    int StockTransferId,
    string DocumentCode,
    StockTransferStatus Status,
    byte[] RowVersion,
    IReadOnlyList<StockTransferLineExecutionSummaryDto> Lines);

public sealed record StockTransferLineOutcomeDto(
    int LineId,
    string ProductDisplayName,
    string UnitDisplayName,
    decimal DispatchedQuantity,
    decimal ReceivedQuantity,
    decimal DamagedQuantity,
    decimal LostQuantity,
    decimal ReturnedQuantity,
    decimal RemainingInTransit,
    IReadOnlyList<string> SerialSummary);

public sealed record TransferTimelineStepDto(
    string StepCode,
    string StepTitle,
    string IconKind,
    DateTime? OccurredAt,
    string? PerformerName,
    string StatusState,
    string? Reason = null);
