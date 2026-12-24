using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using QuanLyHangHoa.Data;
using QuanLyHangHoa.Inventory;
using QuanLyHangHoa.Models;

namespace QuanLyHangHoa.Services
{
    public sealed record ReceiveTransferLineItem(
        int StockTransferLineId,
        decimal BaseQuantity,
        IReadOnlyList<int>? SelectedStockTransferLineSerialIds = null);

    public sealed record ReceiveTransferRequest(
        IReadOnlyList<ReceiveTransferLineItem> Lines,
        string? Notes = null);

    public sealed record RecordIncidentLineItem(
        int StockTransferLineId,
        decimal BaseQuantity,
        IReadOnlyList<int>? IncidentLineSerialIds = null);

    public sealed record RecordIncidentAttachmentItem(
        string FileName,
        string MediaType,
        byte[] Content);

    public sealed record RecordIncidentRequest(
        TransferIncidentType Type,
        int ReportedTransporterUserId,
        DateTime OccurredAt,
        string Description,
        IReadOnlyList<RecordIncidentLineItem> Lines,
        IReadOnlyList<RecordIncidentAttachmentItem>? Attachments = null);

    public partial class StockTransferService
    {
        private readonly Func<AppDbContext> _contextFactory;
        private readonly DatabaseWriteExecutor _writeExecutor;

        public StockTransferService(Func<AppDbContext> contextFactory)
        {
            _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
            _writeExecutor = new DatabaseWriteExecutor(contextFactory);
        }

        private static HashSet<int>? GetAuthorizedWarehouseIdsForActor(AppDbContext db, int actorUserId)
        {
            if (actorUserId <= 0)
            {
                throw new ArgumentException("Actor user ID phải hợp lệ (> 0).", nameof(actorUserId));
            }

            var actor = db.AppUsers.AsNoTracking().FirstOrDefault(u => u.Id == actorUserId);
            if (actor == null || !actor.IsActive)
            {
                throw new UnauthorizedAccessException("Tài khoản không tồn tại hoặc đã bị vô hiệu hóa.");
            }

            var hasTransferCapability =
                AuthorizationService.CanPerform(actor, PermissionAction.CreateStockTransfer) ||
                AuthorizationService.CanPerform(actor, PermissionAction.ApproveStockTransfer) ||
                AuthorizationService.CanPerform(actor, PermissionAction.DispatchStockTransfer) ||
                AuthorizationService.CanPerform(actor, PermissionAction.ReceiveStockTransfer) ||
                AuthorizationService.CanPerform(actor, PermissionAction.ManageTransferIncident);

            if (!hasTransferCapability)
            {
                throw new UnauthorizedAccessException("Bạn không có quyền truy cập vào chức năng Chuyển kho.");
            }

            if (string.Equals(actor.RoleCode, "Quản trị viên", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(actor.RoleCode, "Quản lý", StringComparison.OrdinalIgnoreCase))
            {
                return null; // Wildcard access for Admin and Manager
            }

            return db.AppUserWarehouses
                .AsNoTracking()
                .Where(uw => uw.AppUserId == actorUserId && uw.IsActive)
                .Select(uw => uw.WarehouseId)
                .ToHashSet();
        }

        public virtual List<StockTransfer> GetAll(int actorUserId)
        {
            using var db = _contextFactory();
            var authorized = GetAuthorizedWarehouseIdsForActor(db, actorUserId);

            IQueryable<StockTransfer> query = db.StockTransfers.AsNoTracking()
                .Include(s => s.FromWarehouse)
                .Include(s => s.ToWarehouse)
                .Include(s => s.TransporterUser)
                .Include(s => s.Creator)
                .Include(s => s.Lines)
                    .ThenInclude(d => d.Product);

            if (authorized != null)
            {
                query = query.Where(s => authorized.Contains(s.FromWarehouseId) || authorized.Contains(s.ToWarehouseId));
            }

            return query
                .OrderByDescending(s => s.CreatedAt)
                .ToList();
        }

        public virtual StockTransfer? GetById(int id, int actorUserId)
        {
            using var db = _contextFactory();
            var authorized = GetAuthorizedWarehouseIdsForActor(db, actorUserId);

            var transfer = db.StockTransfers.AsNoTracking()
                .AsSplitQuery()
                .Include(s => s.FromWarehouse)
                .Include(s => s.ToWarehouse)
                .Include(s => s.TransporterUser)
                .Include(s => s.Creator)
                .Include(s => s.Approver)
                .Include(s => s.Rejecter)
                .Include(s => s.SourceHandedOverByUser)
                .Include(s => s.ReturnedByUser)
                .Include(s => s.Lines)
                    .ThenInclude(d => d.Product)
                .Include(s => s.Lines)
                    .ThenInclude(d => d.Unit)
                .Include(s => s.Lines)
                    .ThenInclude(d => d.ProductSerials)
                .Include(s => s.Lines)
                    .ThenInclude(d => d.SerialSelections)
                        .ThenInclude(ss => ss.ProductSerial)
                .Include(s => s.Receipts)
                    .ThenInclude(r => r.Receiver)
                .Include(s => s.Receipts)
                    .ThenInclude(r => r.Lines)
                        .ThenInclude(rl => rl.StockTransferLine)
                            .ThenInclude(stl => stl.Product)
                .Include(s => s.Receipts)
                    .ThenInclude(r => r.Lines)
                        .ThenInclude(rl => rl.Serials)
                            .ThenInclude(rs => rs.TransferLineSerial)
                                .ThenInclude(stls => stls.ProductSerial)
                .Include(s => s.Incidents)
                    .ThenInclude(i => i.ReportedTransporter)
                .Include(s => s.Incidents)
                    .ThenInclude(i => i.RecordedByUser)
                .Include(s => s.Incidents)
                    .ThenInclude(i => i.Approver)
                .Include(s => s.Incidents)
                    .ThenInclude(i => i.Lines)
                        .ThenInclude(il => il.StockTransferLine)
                            .ThenInclude(stl => stl.Product)
                .Include(s => s.Incidents)
                    .ThenInclude(i => i.Lines)
                        .ThenInclude(il => il.Serials)
                            .ThenInclude(isrl => isrl.TransferLineSerial)
                                .ThenInclude(stls => stls.ProductSerial)
                .FirstOrDefault(s => s.Id == id);

            if (transfer == null) return null;

            if (authorized != null && !authorized.Contains(transfer.FromWarehouseId) && !authorized.Contains(transfer.ToWarehouseId))
            {
                return null; // Fail-closed
            }

            if (transfer.Incidents != null)
            {
                var incidentIds = transfer.Incidents.Select(i => i.Id).ToList();
                if (incidentIds.Count > 0)
                {
                    var attachments = db.StockTransferIncidentAttachments
                        .AsNoTracking()
                        .Where(a => incidentIds.Contains(a.StockTransferIncidentId))
                        .Select(a => new StockTransferIncidentAttachment
                        {
                            Id = a.Id,
                            StockTransferIncidentId = a.StockTransferIncidentId,
                            FileName = a.FileName,
                            MediaType = a.MediaType,
                            ByteLength = a.ByteLength,
                            Sha256 = a.Sha256,
                            UploadedBy = a.UploadedBy,
                            UploadedAt = a.UploadedAt,
                            Content = Array.Empty<byte>()
                        })
                        .ToList();

                    var attachmentsByIncident = attachments.GroupBy(a => a.StockTransferIncidentId).ToDictionary(g => g.Key, g => g.ToList());
                    foreach (var inc in transfer.Incidents)
                    {
                        if (attachmentsByIncident.TryGetValue(inc.Id, out var incAtts))
                        {
                            inc.Attachments = incAtts;
                        }
                    }
                }
            }

            return transfer;
        }

        public async Task<byte[]> GetIncidentAttachmentContentAsync(int attachmentId, int actorUserId, CancellationToken cancellationToken = default)
        {
            using var db = _contextFactory();
            var authorized = GetAuthorizedWarehouseIdsForActor(db, actorUserId);

            var att = await db.StockTransferIncidentAttachments
                .AsNoTracking()
                .Include(a => a.Incident)
                    .ThenInclude(i => i.StockTransfer)
                .Where(a => a.Id == attachmentId)
                .FirstOrDefaultAsync(cancellationToken);

            if (att == null) return Array.Empty<byte>();

            if (att.Incident?.StockTransfer != null && authorized != null)
            {
                if (!authorized.Contains(att.Incident.StockTransfer.FromWarehouseId) && !authorized.Contains(att.Incident.StockTransfer.ToWarehouseId))
                {
                    throw new UnauthorizedAccessException("Bạn không có quyền truy cập ảnh sự cố của kho này.");
                }
            }

            return att.Content ?? Array.Empty<byte>();
        }

        public async Task<StockTransferExecutionSummaryDto> GetExecutionSummaryAsync(int stockTransferId, int actorUserId, CancellationToken cancellationToken = default)
        {
            using var db = _contextFactory();
            var authorized = GetAuthorizedWarehouseIdsForActor(db, actorUserId);

            var transfer = await db.StockTransfers
                .AsNoTracking()
                .Include(t => t.Lines).ThenInclude(l => l.Product)
                .Include(t => t.Lines).ThenInclude(l => l.Unit)
                .Include(t => t.Lines).ThenInclude(l => l.SerialSelections).ThenInclude(ss => ss.ProductSerial)
                .FirstOrDefaultAsync(t => t.Id == stockTransferId, cancellationToken)
                ?? throw new InventoryDomainException("Không tìm thấy phiếu chuyển kho.");

            if (authorized != null && !authorized.Contains(transfer.FromWarehouseId) && !authorized.Contains(transfer.ToWarehouseId))
            {
                throw new UnauthorizedAccessException("Bạn không có quyền truy cập phiếu chuyển kho này.");
            }

            var lineIds = transfer.Lines.Select(l => l.Id).ToList();

            var receiptsRaw = await db.StockTransferReceiptLines
                .AsNoTracking()
                .Where(rl => lineIds.Contains(rl.StockTransferLineId))
                .Select(rl => new { rl.StockTransferLineId, rl.BaseQuantity })
                .ToListAsync(cancellationToken);

            var receiptsByLine = receiptsRaw
                .GroupBy(rl => rl.StockTransferLineId)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.BaseQuantity));

            var approvedIncidentsRaw = await db.StockTransferIncidentLines
                .AsNoTracking()
                .Where(il => lineIds.Contains(il.StockTransferLineId) && il.Incident.Status == TransferIncidentStatus.Approved.ToString())
                .Select(il => new { il.StockTransferLineId, il.BaseQuantity })
                .ToListAsync(cancellationToken);

            var approvedIncidentsByLine = approvedIncidentsRaw
                .GroupBy(il => il.StockTransferLineId)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.BaseQuantity));

            var pendingIncidentsRaw = await db.StockTransferIncidentLines
                .AsNoTracking()
                .Where(il => lineIds.Contains(il.StockTransferLineId) && il.Incident.Status == TransferIncidentStatus.Pending.ToString())
                .Select(il => new { il.StockTransferLineId, il.BaseQuantity })
                .ToListAsync(cancellationToken);

            var pendingIncidentsByLine = pendingIncidentsRaw
                .GroupBy(il => il.StockTransferLineId)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.BaseQuantity));

            var pendingIncidentSerialIds = (await db.StockTransferIncidentSerials
                .AsNoTracking()
                .Where(isrl => isrl.IncidentLine.Incident.StockTransferId == stockTransferId &&
                               isrl.IncidentLine.Incident.Status == TransferIncidentStatus.Pending.ToString())
                .Select(isrl => isrl.StockTransferLineSerialId)
                .ToListAsync(cancellationToken)).ToHashSet();

            var lineSummaries = new List<StockTransferLineExecutionSummaryDto>();
            foreach (var line in transfer.Lines)
            {
                var inTransitSerials = line.SerialSelections?
                    .Where(s => s.ProductSerial != null &&
                                s.ProductSerial.CurrentStatus == SerialStatus.InTransit.ToString() &&
                                !pendingIncidentSerialIds.Contains(s.Id))
                    .Select(s => new SerialOptionItemDto(s.Id, s.ProductSerial!.SerialNumber))
                    .ToList() ?? new List<SerialOptionItemDto>();

                receiptsByLine.TryGetValue(line.Id, out var alreadyReceived);
                approvedIncidentsByLine.TryGetValue(line.Id, out var approvedIncidents);
                pendingIncidentsByLine.TryGetValue(line.Id, out var pendingIncidents);

                var remaining = Math.Max(0m, line.BaseQuantity - alreadyReceived - approvedIncidents - pendingIncidents);
                var isSerial = line.Product?.IsSerialTracked ?? false;
                var availableCount = isSerial ? (decimal)inTransitSerials.Count : remaining;

                lineSummaries.Add(new StockTransferLineExecutionSummaryDto(
                    line.Id,
                    line.ProductId,
                    line.Product?.DisplayName ?? $"SP #{line.ProductId}",
                    line.Unit?.DisplayName ?? "Cái",
                    isSerial,
                    line.BaseQuantity,
                    alreadyReceived,
                    approvedIncidents,
                    pendingIncidents,
                    availableCount,
                    inTransitSerials));
            }

            return new StockTransferExecutionSummaryDto(
                transfer.Id,
                transfer.DocumentCode,
                Enum.TryParse<StockTransferStatus>(transfer.Status, out var status) ? status : StockTransferStatus.Draft,
                transfer.RowVersion,
                lineSummaries);
        }

        public async Task<byte[]> LoadRowVersionAsync(int stockTransferId, CancellationToken cancellationToken = default)
        {
            using var db = _contextFactory();
            var rowVersion = await db.StockTransfers
                .Where(t => t.Id == stockTransferId)
                .Select(t => t.RowVersion)
                .FirstOrDefaultAsync(cancellationToken);

            return rowVersion ?? Array.Empty<byte>();
        }

        public async Task<IReadOnlyList<AuditLog>> GetAuditLogsAsync(int stockTransferId, int actorUserId, CancellationToken cancellationToken = default)
        {
            using var db = _contextFactory();
            var authorized = GetAuthorizedWarehouseIdsForActor(db, actorUserId);

            var transfer = await db.StockTransfers
                .AsNoTracking()
                .Where(t => t.Id == stockTransferId)
                .Select(t => new { t.FromWarehouseId, t.ToWarehouseId })
                .FirstOrDefaultAsync(cancellationToken);

            if (authorized != null)
            {
                if (transfer == null || (!authorized.Contains(transfer.FromWarehouseId) && !authorized.Contains(transfer.ToWarehouseId)))
                {
                    return Array.Empty<AuditLog>();
                }
            }

            return await db.AuditLogs
                .AsNoTracking()
                .Include(a => a.Performer)
                .Where(a => a.EntityName == "StockTransfer" && a.EntityId == stockTransferId)
                .OrderByDescending(a => a.PerformedAt)
                .ToListAsync(cancellationToken);
        }

        private static readonly StockTransferLifecycleService _lifecycle = new();

        private static Warehouse EnsureValidPhysicalWarehouse(AppDbContext db, int warehouseId, string warehouseRoleName = "Kho")
        {
            var wh = db.Warehouses.Find(warehouseId)
                ?? throw new InventoryDomainException($"{warehouseRoleName} id {warehouseId} không tồn tại.");
            if (!wh.IsActive)
            {
                throw new InventoryDomainException($"{warehouseRoleName} '{wh.DisplayName}' đang bị vô hiệu hóa.");
            }
            if (wh.Kind != WarehouseKind.Physical.ToString() && !string.IsNullOrEmpty(wh.Kind))
            {
                throw new InventoryDomainException($"{warehouseRoleName} '{wh.DisplayName}' không phải là kho vật lý (Kind: {wh.Kind}). Không thể thực hiện chuyển kho.");
            }
            return wh;
        }

        // Quyền quản trị / lập kế hoạch / duyệt phiếu: Admin và Manager được thao tác toàn hệ thống
        private static void EnsureManagementWarehouseAccess(AppDbContext db, int userId, int warehouseId, string warehouseRoleName = "Kho")
        {
            EnsureValidPhysicalWarehouse(db, warehouseId, warehouseRoleName);

            var user = db.AppUsers.Find(userId)
                ?? throw new InventoryDomainException("Người dùng không tồn tại.");

            if (string.Equals(user.RoleCode, "Quản trị viên", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(user.RoleCode, "Quản lý", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var hasAccess = db.AppUserWarehouses.Any(uw =>
                uw.AppUserId == userId &&
                uw.WarehouseId == warehouseId &&
                uw.IsActive);

            if (!hasAccess)
            {
                var wh = db.Warehouses.Find(warehouseId);
                var whName = wh?.DisplayName ?? warehouseId.ToString();
                throw new InventoryDomainException($"Người dùng không được phân quyền thao tác tại {warehouseRoleName.ToLower()} {whName}.");
            }
        }

        // Quyền thực thi vật lý tại kho (Bàn giao xuất kho, Nhận hàng, Nhận hàng hoàn):
        // Chỉ Quản trị viên được wildcard; Quản lý và Nhân viên BẮT BUỘC phải được phân công tại kho đó.
        private static void EnsurePhysicalWarehouseActionAccess(AppDbContext db, int userId, int warehouseId, string warehouseRoleName = "Kho")
        {
            EnsureValidPhysicalWarehouse(db, warehouseId, warehouseRoleName);

            var user = db.AppUsers.Find(userId)
                ?? throw new InventoryDomainException("Người dùng không tồn tại.");

            if (string.Equals(user.RoleCode, "Quản trị viên", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var hasAccess = db.AppUserWarehouses.Any(uw =>
                uw.AppUserId == userId &&
                uw.WarehouseId == warehouseId &&
                uw.IsActive);

            if (!hasAccess)
            {
                var wh = db.Warehouses.Find(warehouseId);
                var whName = wh?.DisplayName ?? warehouseId.ToString();
                throw new InventoryDomainException($"Người dùng không được phân quyền thao tác tại {warehouseRoleName.ToLower()} {whName}.");
            }
        }

        // Quyền báo cáo sự cố tại kho nguồn hoặc kho đích:
        // Quản trị viên wildcard; Quản lý và Nhân viên phải được gán ít nhất 1 trong 2 kho.
        private static void EnsureEitherPhysicalWarehouseActionAccess(AppDbContext db, int userId, int sourceWarehouseId, int destWarehouseId)
        {
            EnsureValidPhysicalWarehouse(db, sourceWarehouseId, "Kho xuất");
            EnsureValidPhysicalWarehouse(db, destWarehouseId, "Kho nhập");

            var user = db.AppUsers.Find(userId)
                ?? throw new InventoryDomainException("Người dùng không tồn tại.");

            if (string.Equals(user.RoleCode, "Quản trị viên", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(user.RoleCode, "Quản lý", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var hasAccess = db.AppUserWarehouses.Any(uw =>
                uw.AppUserId == userId &&
                (uw.WarehouseId == sourceWarehouseId || uw.WarehouseId == destWarehouseId) &&
                uw.IsActive);

            if (!hasAccess)
            {
                throw new InventoryDomainException("Người dùng không được phân quyền thao tác tại kho xuất hoặc kho nhập của phiếu chuyển.");
            }
        }

        private static void AddAudit(AppDbContext db, string actionCode, int transferId, string? beforeJson, string? afterJson, int userId)
        {
            db.AuditLogs.Add(new AuditLog
            {
                EntityName = "StockTransfer",
                EntityId = transferId,
                ActionCode = actionCode,
                PerformedBy = userId,
                PerformedAt = DateTime.UtcNow,
                BeforeJson = beforeJson,
                AfterJson = afterJson
            });
        }

        private static string Serialize(StockTransfer transfer) =>
            JsonSerializer.Serialize(new
            {
                transfer.Id,
                transfer.DocumentCode,
                transfer.Status,
                transfer.FromWarehouseId,
                transfer.ToWarehouseId,
                transfer.Notes,
                transfer.TransporterUserId,
                transfer.TransporterPhone,
                transfer.ExpectedArrivalAt,
                LineCount = transfer.Lines?.Count ?? 0
            });

        private static string Serialize(object data) =>
            JsonSerializer.Serialize(data);

        private static byte[] SnapshotRowVersion(byte[]? rowVersion)
        {
            if (rowVersion == null || rowVersion.Length == 0)
            {
                throw new InventoryDomainException("Thiếu rowversion của phiếu chuyển kho.");
            }

            return rowVersion.ToArray();
        }

        private static string ComputePayloadFingerprint(object? payload)
        {
            if (payload == null) return string.Empty;
            var json = JsonSerializer.Serialize(payload);
            using var sha = SHA256.Create();
            var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(json));
            return Convert.ToHexString(bytes);
        }

        private static async Task<StockTransferOperation?> CheckOperationReplayAsync(
            AppDbContext db,
            Guid operationId,
            string expectedActionCode,
            int entityId,
            int performedBy,
            CancellationToken cancellationToken,
            string? payloadFingerprint = null)
        {
            if (operationId == Guid.Empty) return null;

            var existingOp = await db.StockTransferOperations.FindAsync(new object[] { operationId }, cancellationToken);
            if (existingOp != null)
            {
                if (!string.Equals(existingOp.ActionCode, expectedActionCode, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InventoryDomainException($"OperationId '{operationId}' đã được sử dụng cho thao tác '{existingOp.ActionCode}'.");
                }
                if (entityId > 0 && existingOp.EntityId > 0 && existingOp.EntityId != entityId)
                {
                    throw new InventoryDomainException($"OperationId '{operationId}' thuộc phiếu #{existingOp.EntityId}, không phải phiếu #{entityId}.");
                }
                if (existingOp.PerformedBy != performedBy)
                {
                    throw new InventoryDomainException($"OperationId '{operationId}' đã được thực hiện bởi user #{existingOp.PerformedBy}.");
                }
                if (!string.IsNullOrEmpty(payloadFingerprint) && !string.IsNullOrEmpty(existingOp.PayloadFingerprint) &&
                    !string.Equals(existingOp.PayloadFingerprint, payloadFingerprint, StringComparison.Ordinal))
                {
                    throw new InventoryDomainException("Dữ liệu thao tác (payload) không khớp với lần thực hiện trước của OperationId này.");
                }
                return existingOp;
            }

            return null;
        }

        private static void RecordOperation(
            AppDbContext db,
            Guid operationId,
            string actionCode,
            int entityId,
            byte[]? rowVersion,
            int performedBy,
            string? payloadFingerprint = null,
            string? resultJson = null)
        {
            if (operationId == Guid.Empty) return;

            db.StockTransferOperations.Add(new StockTransferOperation
            {
                OperationId = operationId,
                ActionCode = actionCode,
                EntityId = entityId,
                RowVersion = rowVersion,
                PayloadFingerprint = payloadFingerprint,
                ResultJson = resultJson,
                PerformedBy = performedBy,
                PerformedAt = DateTime.UtcNow
            });
        }

        private static InventoryPostingService CreatePostingService(
            AppDbContext db,
            IEnumerable<(int ProductId, int WarehouseId)>? balanceKeys = null,
            IEnumerable<ProductSerial>? serials = null)
        {
            var uow = new EfInventoryUnitOfWork(db, commitChanges: false);
            if (balanceKeys != null)
            {
                uow.MarkBalancesLoaded(balanceKeys);
            }
            if (serials != null)
            {
                var serialList = serials.Where(s => s != null).ToList();
                uow.MarkSerialsLoaded(serialList);
                uow.MarkSerialsLoaded(serialList.Select(s => s.SerialNumber));
            }

            return new InventoryPostingService(
                uow,
                new DbDefaultWarehouseProvider(db),
                new SystemClock());
        }

        private sealed class SystemClock : IClock
        {
            public DateTime Now => DateTime.UtcNow;
        }

        private sealed class DbDefaultWarehouseProvider : IDefaultWarehouseProvider
        {
            private readonly AppDbContext _context;
            public DbDefaultWarehouseProvider(AppDbContext context) => _context = context;

            public int GetDefaultWarehouseId()
            {
                return _context.Warehouses
                    .Where(w => w.IsDefault && w.IsActive)
                    .Select(w => w.Id)
                    .FirstOrDefault() switch { 0 => 1, var id => id };
            }
        }

        private sealed record SaveDraftSnapshot(
            int Id,
            string DocumentCode,
            int FromWarehouseId,
            int ToWarehouseId,
            DateTime TransferDate,
            string? Notes,
            int? TransporterUserId,
            string? TransporterPhone,
            DateTime? ExpectedArrivalAt,
            byte[] RowVersion,
            SaveDraftLineSnapshot[] Lines,
            DateTime Timestamp);

        private sealed record SaveDraftLineSnapshot(
            int ProductId,
            int UnitId,
            decimal Quantity,
            decimal BaseQuantity,
            string[] SerialNumbers);
    }
}
