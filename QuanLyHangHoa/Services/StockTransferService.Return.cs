using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using QuanLyHangHoa.Data;
using QuanLyHangHoa.Inventory;
using QuanLyHangHoa.Models;

namespace QuanLyHangHoa.Services
{
    public partial class StockTransferService
    {
        public async Task<byte[]> InitiateReturnAsync(
            int stockTransferId,
            byte[]? expectedRowVersion,
            int userId,
            string reason,
            Guid operationId,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(reason))
            {
                throw new InventoryDomainException("Lý do hoàn hàng không được để trống.");
            }

            var rowVersion = SnapshotRowVersion(expectedRowVersion);
            return await _writeExecutor.ExecuteAsync(
                new DatabaseWriteRequest("stock-transfer.initiate-return", operationId),
                (db, token) => StageInitiateReturnAsync(db, stockTransferId, rowVersion, userId, reason.Trim(), operationId, token),
                (db, token) => db.StockTransferOperations.AnyAsync(op => op.OperationId == operationId, token),
                cancellationToken: cancellationToken);
        }

        internal virtual void InitiateReturn(int stockTransferId, int userId, string reason = "Hoàn hàng") =>
            InitiateReturnAsync(stockTransferId, LoadRowVersionAsync(stockTransferId).GetAwaiter().GetResult(), userId, reason, Guid.NewGuid()).GetAwaiter().GetResult();

        private async Task<byte[]> StageInitiateReturnAsync(
            AppDbContext db,
            int stockTransferId,
            byte[] rowVersion,
            int userId,
            string reason,
            Guid operationId,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(reason))
            {
                throw new InventoryDomainException("Lý do hoàn hàng không được để trống.");
            }

            var actor = AuthorizationService.RequireFreshActor(db, userId, PermissionAction.ReceiveStockTransfer);

            var transfer = await db.StockTransfers
                .FirstOrDefaultAsync(t => t.Id == stockTransferId, cancellationToken)
                ?? throw new InventoryDomainException("Không tìm thấy phiếu chuyển kho.");

            EnsurePhysicalWarehouseActionAccess(db, userId, transfer.ToWarehouseId, "Kho nhập");

            var payloadFingerprint = ComputePayloadFingerprint(new { reason = reason.Trim() });

            var existingOp = await CheckOperationReplayAsync(db, operationId, "InitiateReturn", stockTransferId, userId, cancellationToken, payloadFingerprint);
            if (existingOp != null)
            {
                return transfer.RowVersion;
            }

            var hasReceipts = await db.StockTransferReceipts.AnyAsync(r => r.StockTransferId == transfer.Id, cancellationToken);
            var hasApprovedIncidents = await db.StockTransferIncidents.AnyAsync(i => i.StockTransferId == transfer.Id && i.Status == TransferIncidentStatus.Approved.ToString(), cancellationToken);
            var hasPendingIncidents = await db.StockTransferIncidents.AnyAsync(i => i.StockTransferId == transfer.Id && i.Status == TransferIncidentStatus.Pending.ToString(), cancellationToken);

            if (hasPendingIncidents)
            {
                throw new InventoryDomainException("Không thể yêu cầu hoàn hàng khi còn biên bản sự cố đang chờ duyệt. Vui lòng xử lý sự cố trước.");
            }

            var currentStatus = Enum.Parse<StockTransferStatus>(transfer.Status);
            var nextStatus = _lifecycle.StartReturn(currentStatus, hasOutcomes: hasReceipts || hasApprovedIncidents);

            db.Entry(transfer).Property(t => t.RowVersion).OriginalValue = rowVersion;

            var beforeJson = Serialize(transfer);
            transfer.Status = nextStatus.ToString();
            transfer.ReturnReason = reason.Trim();
            transfer.ReturnRequestedBy = userId;
            transfer.ReturnRequestedAt = DateTime.UtcNow;
            transfer.UpdatedBy = userId;
            transfer.UpdatedAt = DateTime.UtcNow;

            RecordOperation(db, operationId, "InitiateReturn", transfer.Id, transfer.RowVersion, userId, payloadFingerprint: payloadFingerprint);
            AddAudit(db, AuditActionCode.ReturnStockTransfer.ToString(), transfer.Id, beforeJson, Serialize(transfer), userId);
            await db.SaveChangesAsync(cancellationToken);
            return transfer.RowVersion;
        }

        public async Task<byte[]> ReceiveReturnAsync(
            int stockTransferId,
            byte[]? expectedRowVersion,
            int userId,
            Guid operationId,
            CancellationToken cancellationToken = default)
        {
            var rowVersion = SnapshotRowVersion(expectedRowVersion);
            return await _writeExecutor.ExecuteAsync(
                new DatabaseWriteRequest("stock-transfer.receive-return", operationId),
                (db, token) => StageReceiveReturnAsync(db, stockTransferId, rowVersion, userId, operationId, token),
                (db, token) => db.StockTransferOperations.AnyAsync(op => op.OperationId == operationId, token),
                cancellationToken: cancellationToken);
        }

        internal virtual void ReceiveReturn(int stockTransferId, int userId) =>
            ReceiveReturnAsync(stockTransferId, LoadRowVersionAsync(stockTransferId).GetAwaiter().GetResult(), userId, Guid.NewGuid()).GetAwaiter().GetResult();

        private async Task<byte[]> StageReceiveReturnAsync(
            AppDbContext db,
            int stockTransferId,
            byte[] rowVersion,
            int userId,
            Guid operationId,
            CancellationToken cancellationToken)
        {
            var actor = AuthorizationService.RequireFreshActor(db, userId, PermissionAction.DispatchStockTransfer);

            var transfer = await db.StockTransfers
                .Include(t => t.Lines)
                    .ThenInclude(l => l.SerialSelections)
                        .ThenInclude(ss => ss.ProductSerial)
                .FirstOrDefaultAsync(t => t.Id == stockTransferId, cancellationToken)
                ?? throw new InventoryDomainException("Không tìm thấy phiếu chuyển kho.");

            EnsurePhysicalWarehouseActionAccess(db, userId, transfer.FromWarehouseId, "Kho xuất");

            var existingOp = await CheckOperationReplayAsync(db, operationId, "ReceiveReturn", stockTransferId, userId, cancellationToken);
            if (existingOp != null)
            {
                return transfer.RowVersion;
            }

            var currentStatus = Enum.Parse<StockTransferStatus>(transfer.Status);
            var nextStatus = _lifecycle.CompleteReturn(currentStatus);

            db.Entry(transfer).Property(t => t.RowVersion).OriginalValue = rowVersion;

            var inTransitWarehouse = await db.Warehouses
                .FirstOrDefaultAsync(w => w.Kind == WarehouseKind.InTransit.ToString(), cancellationToken)
                ?? throw new InventoryDomainException("Không tìm thấy kho trung chuyển hệ thống.");

            var beforeJson = Serialize(transfer);

            var returnPostingLines = new List<PostStockTransferReturnLineCommand>();
            foreach (var line in transfer.Lines)
            {
                var serialNumbers = line.SerialSelections.Select(ss => ss.ProductSerial.SerialNumber).ToList();
                returnPostingLines.Add(new PostStockTransferReturnLineCommand(
                    line.ProductId,
                    line.BaseQuantity,
                    serialNumbers
                ));
            }

            var productIds = transfer.Lines.Select(l => l.ProductId).Distinct().ToList();
            await db.Products
                .Where(p => productIds.Contains(p.Id))
                .ToListAsync(cancellationToken);

            var warehouseIds = new[] { inTransitWarehouse.Id, transfer.FromWarehouseId };
            var balanceKeys = productIds.SelectMany(pid => warehouseIds.Select(wid => (pid, wid))).ToList();
            await db.StockBalances
                .Where(b => productIds.Contains(b.ProductId) && (b.WarehouseId == inTransitWarehouse.Id || b.WarehouseId == transfer.FromWarehouseId))
                .ToListAsync(cancellationToken);

            var allSerials = transfer.Lines
                .SelectMany(l => l.SerialSelections)
                .Select(ss => ss.ProductSerial)
                .Where(s => s != null)
                .ToList();

            var postingService = CreatePostingService(db, balanceKeys, allSerials!);
            postingService.PostStockTransferReturn(new PostStockTransferReturnCommand(
                transfer.Id,
                inTransitWarehouse.Id,
                transfer.FromWarehouseId,
                returnPostingLines,
                userId
            ));

            transfer.Status = nextStatus.ToString();
            transfer.ReturnedBy = userId;
            transfer.ReturnedAt = DateTime.UtcNow;
            transfer.CompletedAt = DateTime.UtcNow;
            transfer.UpdatedBy = userId;
            transfer.UpdatedAt = DateTime.UtcNow;

            RecordOperation(db, operationId, "ReceiveReturn", transfer.Id, transfer.RowVersion, userId);
            AddAudit(db, "ReceiveReturnStockTransfer", transfer.Id, beforeJson, Serialize(transfer), userId);
            await db.SaveChangesAsync(cancellationToken);
            return transfer.RowVersion;
        }
    }
}
