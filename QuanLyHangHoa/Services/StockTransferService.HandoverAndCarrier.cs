using System;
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
        public async Task<byte[]> ConfirmSourceHandoverAsync(
            int stockTransferId,
            byte[]? expectedRowVersion,
            int userId,
            Guid operationId,
            CancellationToken cancellationToken = default)
        {
            var rowVersion = SnapshotRowVersion(expectedRowVersion);
            return await _writeExecutor.ExecuteAsync(
                new DatabaseWriteRequest("stock-transfer.confirm-handover", operationId),
                (db, token) => StageConfirmSourceHandoverAsync(db, stockTransferId, rowVersion, userId, operationId, token),
                (db, token) => db.StockTransferOperations.AnyAsync(op => op.OperationId == operationId, token),
                cancellationToken: cancellationToken);
        }

        internal virtual void ConfirmSourceHandover(int stockTransferId, int userId) =>
            ConfirmSourceHandoverAsync(stockTransferId, LoadRowVersionAsync(stockTransferId).GetAwaiter().GetResult(), userId, Guid.NewGuid()).GetAwaiter().GetResult();

        private async Task<byte[]> StageConfirmSourceHandoverAsync(
            AppDbContext db,
            int stockTransferId,
            byte[] rowVersion,
            int userId,
            Guid operationId,
            CancellationToken cancellationToken)
        {
            var actor = AuthorizationService.RequireFreshActor(db, userId, PermissionAction.DispatchStockTransfer);

            var transfer = await db.StockTransfers
                .FirstOrDefaultAsync(t => t.Id == stockTransferId, cancellationToken)
                ?? throw new InventoryDomainException("Không tìm thấy phiếu chuyển kho.");

            EnsurePhysicalWarehouseActionAccess(db, userId, transfer.FromWarehouseId, "Kho xuất");

            var existingOp = await CheckOperationReplayAsync(db, operationId, "ConfirmSourceHandover", stockTransferId, userId, cancellationToken);
            if (existingOp != null)
            {
                return transfer.RowVersion;
            }

            var currentStatus = Enum.Parse<StockTransferStatus>(transfer.Status);
            var nextStatus = _lifecycle.ConfirmSourceHandover(currentStatus);

            db.Entry(transfer).Property(t => t.RowVersion).OriginalValue = rowVersion;

            var beforeJson = Serialize(transfer);
            transfer.Status = nextStatus.ToString();
            transfer.SourceHandedOverBy = userId;
            transfer.SourceHandedOverAt = DateTime.UtcNow;
            transfer.UpdatedBy = userId;
            transfer.UpdatedAt = DateTime.UtcNow;

            RecordOperation(db, operationId, "ConfirmSourceHandover", transfer.Id, transfer.RowVersion, userId);
            AddAudit(db, "ConfirmSourceHandover", transfer.Id, beforeJson, Serialize(transfer), userId);
            await db.SaveChangesAsync(cancellationToken);
            return transfer.RowVersion;
        }

        public async Task<byte[]> WithdrawSourceHandoverAsync(
            int stockTransferId,
            byte[]? expectedRowVersion,
            int userId,
            string reason,
            Guid operationId,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(reason))
            {
                throw new InventoryDomainException("Lý do rút bàn giao không được để trống.");
            }

            var rowVersion = SnapshotRowVersion(expectedRowVersion);
            return await _writeExecutor.ExecuteAsync(
                new DatabaseWriteRequest("stock-transfer.withdraw-handover", operationId),
                (db, token) => StageWithdrawSourceHandoverAsync(db, stockTransferId, rowVersion, userId, reason.Trim(), operationId, token),
                (db, token) => db.StockTransferOperations.AnyAsync(op => op.OperationId == operationId, token),
                cancellationToken: cancellationToken);
        }

        internal virtual void WithdrawSourceHandover(int stockTransferId, int userId, string reason = "Rút bàn giao") =>
            WithdrawSourceHandoverAsync(stockTransferId, LoadRowVersionAsync(stockTransferId).GetAwaiter().GetResult(), userId, reason, Guid.NewGuid()).GetAwaiter().GetResult();

        private async Task<byte[]> StageWithdrawSourceHandoverAsync(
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
                throw new InventoryDomainException("Lý do rút bàn giao không được để trống.");
            }

            var actor = AuthorizationService.RequireFreshActor(db, userId, PermissionAction.DispatchStockTransfer);

            var transfer = await db.StockTransfers
                .FirstOrDefaultAsync(t => t.Id == stockTransferId, cancellationToken)
                ?? throw new InventoryDomainException("Không tìm thấy phiếu chuyển kho.");

            var isManagerOrAdmin = string.Equals(actor.RoleCode, "Quản trị viên", StringComparison.OrdinalIgnoreCase) ||
                                   string.Equals(actor.RoleCode, "Quản lý", StringComparison.OrdinalIgnoreCase);
            if (!isManagerOrAdmin)
            {
                EnsurePhysicalWarehouseActionAccess(db, userId, transfer.FromWarehouseId, "Kho xuất");
            }

            var payloadFingerprint = ComputePayloadFingerprint(new { reason = reason.Trim() });

            var existingOp = await CheckOperationReplayAsync(db, operationId, "WithdrawSourceHandover", stockTransferId, userId, cancellationToken, payloadFingerprint);
            if (existingOp != null)
            {
                return transfer.RowVersion;
            }

            var currentStatus = Enum.Parse<StockTransferStatus>(transfer.Status);
            var nextStatus = _lifecycle.WithdrawSourceHandover(currentStatus);

            db.Entry(transfer).Property(t => t.RowVersion).OriginalValue = rowVersion;

            var beforeJson = Serialize(transfer);
            transfer.Status = nextStatus.ToString();
            transfer.SourceHandedOverBy = null;
            transfer.SourceHandedOverAt = null;
            transfer.UpdatedBy = userId;
            transfer.UpdatedAt = DateTime.UtcNow;

            RecordOperation(db, operationId, "WithdrawSourceHandover", transfer.Id, transfer.RowVersion, userId, payloadFingerprint: payloadFingerprint);
            AddAudit(db, "WithdrawSourceHandover", transfer.Id, beforeJson, Serialize(transfer), userId);
            await db.SaveChangesAsync(cancellationToken);
            return transfer.RowVersion;
        }

        public async Task<byte[]> AcceptCarrierAsync(
            int stockTransferId,
            byte[]? expectedRowVersion,
            int handoverUserId,
            string carrierUsername,
            string carrierPassword,
            Guid operationId,
            CancellationToken cancellationToken = default)
        {
            var rowVersion = SnapshotRowVersion(expectedRowVersion);

            if (handoverUserId <= 0)
            {
                throw new InventoryDomainException("Người thực hiện bàn giao không hợp lệ.");
            }

            if (string.IsNullOrWhiteSpace(carrierUsername) || string.IsNullOrWhiteSpace(carrierPassword))
            {
                throw new InventoryDomainException("Tài xế phải nhập đầy đủ tên đăng nhập và mật khẩu.");
            }

            // P1: Xác thực tài xế độc lập qua AuthenticationService để lockout/failed attempts luôn được commit qua DatabaseWriteExecutor
            var authService = new AuthenticationService(_contextFactory);
            var loginResult = await authService.AuthenticateAsync(carrierUsername, carrierPassword, Guid.NewGuid(), cancellationToken, successfulOperationId: operationId);

            if (loginResult.Status != LoginStatus.Success || loginResult.User == null)
            {
                var errorMsg = loginResult.Status switch
                {
                    LoginStatus.LockedOut => "Tài khoản tài xế đã bị tạm khóa do nhập sai mật khẩu nhiều lần.",
                    LoginStatus.Inactive => "Tài khoản tài xế đã bị vô hiệu hóa.",
                    _ => "Tên đăng nhập hoặc mật khẩu của tài xế không chính xác."
                };
                throw new InventoryDomainException(errorMsg);
            }

            var carrierUser = loginResult.User;
            if (carrierUser.MustChangePassword)
                throw new InventoryDomainException("Tài xế phải đổi mật khẩu tạm trước khi nhận hàng.");

            return await _writeExecutor.ExecuteAsync(
                new DatabaseWriteRequest("stock-transfer.accept-carrier", operationId),
                (db, token) => StageAcceptCarrierAsync(db, stockTransferId, rowVersion, handoverUserId, carrierUser, operationId, token),
                (db, token) => db.StockTransferOperations.AnyAsync(op => op.OperationId == operationId, token),
                cancellationToken: cancellationToken);
        }

        private async Task<byte[]> StageAcceptCarrierAsync(
            AppDbContext db,
            int stockTransferId,
            byte[] rowVersion,
            int handoverUserId,
            AppUser carrierUser,
            Guid operationId,
            CancellationToken cancellationToken)
        {
            var transfer = await db.StockTransfers
                .Include(t => t.Lines)
                    .ThenInclude(l => l.Product)
                .Include(t => t.Lines)
                    .ThenInclude(l => l.SerialSelections)
                        .ThenInclude(ss => ss.ProductSerial)
                .FirstOrDefaultAsync(t => t.Id == stockTransferId, cancellationToken)
                ?? throw new InventoryDomainException("Không tìm thấy phiếu chuyển kho.");

            if (handoverUserId <= 0)
            {
                throw new InventoryDomainException("Người thực hiện bàn giao không hợp lệ.");
            }

            var handoverUser = await db.AppUsers.FindAsync(new object[] { handoverUserId }, cancellationToken)
                ?? throw new InventoryDomainException("Người thực hiện bàn giao không tồn tại.");

            if (!handoverUser.IsActive || handoverUser.MustChangePassword)
            {
                throw new InventoryDomainException("Tài khoản người bàn giao đã bị vô hiệu hóa.");
            }

            EnsurePhysicalWarehouseActionAccess(db, handoverUserId, transfer.FromWarehouseId, "Kho xuất");

            var payloadFingerprint = ComputePayloadFingerprint(new { carrierUserId = carrierUser.Id, carrierUsername = carrierUser.Username });

            var existingOp = await CheckOperationReplayAsync(db, operationId, "AcceptCarrier", stockTransferId, handoverUserId, cancellationToken, payloadFingerprint);
            if (existingOp != null)
            {
                return transfer.RowVersion;
            }

            var currentStatus = Enum.Parse<StockTransferStatus>(transfer.Status);
            var nextStatus = _lifecycle.AcceptCarrier(currentStatus);

            var freshCarrier = await db.AppUsers
                .FirstOrDefaultAsync(u => u.Id == carrierUser.Id && u.IsActive && !u.MustChangePassword, cancellationToken)
                ?? throw new InventoryDomainException("Tài khoản tài xế không tồn tại hoặc đã bị vô hiệu hóa.");

            // Fail-closed nếu chưa có TransporterUserId hoặc không khớp với tài xế được chỉ định
            if (!transfer.TransporterUserId.HasValue || transfer.TransporterUserId.Value != freshCarrier.Id)
            {
                throw new InventoryDomainException("Tài xế nhận hàng không khớp với tài xế được chỉ định trong phiếu chuyển kho.");
            }

            db.Entry(transfer).Property(t => t.RowVersion).OriginalValue = rowVersion;

            var inTransitWarehouse = await db.Warehouses
                .FirstOrDefaultAsync(w => w.Kind == WarehouseKind.InTransit.ToString(), cancellationToken)
                ?? throw new InventoryDomainException("Không tìm thấy kho trung chuyển hệ thống.");

            var productIds = transfer.Lines.Select(l => l.ProductId).Distinct().ToList();
            var balanceKeys = productIds.SelectMany(pid => new[] { (pid, transfer.FromWarehouseId), (pid, inTransitWarehouse.Id) }).ToList();
            await db.StockBalances
                .Where(b => productIds.Contains(b.ProductId) && (b.WarehouseId == transfer.FromWarehouseId || b.WarehouseId == inTransitWarehouse.Id))
                .ToListAsync(cancellationToken);

            var allSerials = transfer.Lines
                .SelectMany(l => l.SerialSelections)
                .Select(s => s.ProductSerial)
                .Where(s => s != null)
                .ToList();

            var postingService = CreatePostingService(db, balanceKeys, allSerials!);
            var dispatchLines = transfer.Lines.Select(line => new PostStockTransferDispatchLineCommand(
                line.ProductId,
                line.BaseQuantity,
                line.SerialSelections.Select(ss => ss.ProductSerial.SerialNumber).ToList(),
                line.Id
            )).ToList();

            postingService.PostStockTransferDispatch(new PostStockTransferDispatchCommand(
                transfer.Id,
                transfer.FromWarehouseId,
                inTransitWarehouse.Id,
                dispatchLines,
                carrierUser.Id
            ));

            var beforeJson = Serialize(transfer);
            transfer.Status = nextStatus.ToString();
            transfer.TransporterUserId = carrierUser.Id;
            transfer.CarrierAcceptedBy = carrierUser.Id;
            transfer.CarrierAcceptedAt = DateTime.UtcNow;
            transfer.UpdatedBy = carrierUser.Id;
            transfer.UpdatedAt = DateTime.UtcNow;

            var auditPayload = new
            {
                transfer.Id,
                transfer.DocumentCode,
                transfer.Status,
                transfer.FromWarehouseId,
                transfer.ToWarehouseId,
                transfer.TransporterUserId,
                HandedOverByUserId = handoverUserId,
                CarrierAcceptedByUserId = carrierUser.Id,
                CarrierUsername = carrierUser.Username,
                LineCount = transfer.Lines?.Count ?? 0
            };
            RecordOperation(db, operationId, "AcceptCarrier", transfer.Id, transfer.RowVersion, handoverUserId, payloadFingerprint: payloadFingerprint);
            AddAudit(db, "AcceptCarrier", transfer.Id, beforeJson, Serialize(auditPayload), handoverUserId);
            await db.SaveChangesAsync(cancellationToken);
            return transfer.RowVersion;
        }
    }
}
