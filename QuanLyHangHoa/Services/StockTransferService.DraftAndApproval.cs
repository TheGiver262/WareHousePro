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
        public async Task SaveDraftAsync(
            StockTransfer stockTransfer, List<StockTransferLine> lines, int userId,
            Guid operationId, CancellationToken cancellationToken = default)
        {
            var timestamp = DateTime.Now;
            var eta = stockTransfer.ExpectedArrivalAt;

            var snapshot = new SaveDraftSnapshot(
                stockTransfer.Id,
                string.IsNullOrWhiteSpace(stockTransfer.DocumentCode) ? $"ST-{timestamp:yyyyMMddHHmmss}" : stockTransfer.DocumentCode,
                stockTransfer.FromWarehouseId,
                stockTransfer.ToWarehouseId,
                stockTransfer.TransferDate,
                stockTransfer.Notes,
                stockTransfer.TransporterUserId,
                stockTransfer.TransporterPhone,
                eta,
                stockTransfer.RowVersion?.ToArray() ?? Array.Empty<byte>(),
                lines.Select(line => new SaveDraftLineSnapshot(
                    line.ProductId,
                    line.UnitId,
                    line.Quantity,
                    line.BaseQuantity,
                    line.ProductSerials.Select(serial => serial.SerialNumber).ToArray())).ToArray(),
                timestamp);

            if (snapshot.Id > 0 && snapshot.RowVersion.Length == 0)
            {
                throw new ArgumentException("RowVersion is required for draft updates.", nameof(stockTransfer));
            }

            var committedCode = snapshot.DocumentCode;
            var saved = await _writeExecutor.ExecuteAsync(
                new DatabaseWriteRequest("stock-transfer.save-draft", operationId),
                async (db, token) =>
                {
                    var result = await StageTransferSaveDraftAsync(db, snapshot, userId, operationId, token);
                    committedCode = result.DocumentCode;
                    return result;
                },
                (db, token) => VerifySavedDraftAsync(db, snapshot, committedCode, operationId, token),
                entityKey: snapshot.DocumentCode,
                cancellationToken: cancellationToken);

            stockTransfer.Id = saved.Id;
            stockTransfer.DocumentCode = saved.DocumentCode;
            stockTransfer.RowVersion = saved.RowVersion;
        }

        internal virtual void SaveDraft(StockTransfer stockTransfer, List<StockTransferLine> lines, int userId) =>
            SaveDraftAsync(stockTransfer, lines, userId, Guid.NewGuid()).GetAwaiter().GetResult();

        private static async Task<bool> VerifySavedDraftAsync(
            AppDbContext db,
            SaveDraftSnapshot snapshot,
            string committedCode,
            Guid operationId,
            CancellationToken cancellationToken)
        {
            if (operationId != Guid.Empty)
            {
                return await db.StockTransferOperations.AnyAsync(
                    op => op.OperationId == operationId,
                    cancellationToken);
            }

            if (snapshot.Id > 0)
            {
                return await db.StockTransfers.AnyAsync(
                    item => item.Id == snapshot.Id && item.DocumentCode == committedCode,
                    cancellationToken);
            }

            return await db.StockTransfers.AnyAsync(
                item => item.DocumentCode == committedCode,
                cancellationToken);
        }

        private async Task<(int Id, string DocumentCode, byte[] RowVersion)> StageTransferSaveDraftAsync(
            AppDbContext db,
            SaveDraftSnapshot snapshot,
            int userId,
            Guid operationId,
            CancellationToken cancellationToken)
        {
            var actor = AuthorizationService.RequireFreshActor(db, userId, PermissionAction.CreateStockTransfer);
            EnsureValidPhysicalWarehouse(db, snapshot.ToWarehouseId, "Kho nhập");

            StockTransfer? existing = null;
            if (snapshot.Id > 0)
            {
                existing = await db.StockTransfers
                    .Include(transfer => transfer.Lines)
                        .ThenInclude(line => line.SerialSelections)
                    .SingleOrDefaultAsync(transfer => transfer.Id == snapshot.Id, cancellationToken);

                if (existing is null)
                {
                    throw new InventoryDomainException("chứng từ đã bị xóa");
                }

                EnsureManagementWarehouseAccess(db, userId, existing.FromWarehouseId, "Kho xuất hiện tại");
                if (snapshot.FromWarehouseId != existing.FromWarehouseId)
                {
                    EnsureManagementWarehouseAccess(db, userId, snapshot.FromWarehouseId, "Kho xuất mới");
                }
            }
            else
            {
                EnsureManagementWarehouseAccess(db, userId, snapshot.FromWarehouseId, "Kho xuất");
            }

            var payloadFingerprint = ComputePayloadFingerprint(new
            {
                snapshot.DocumentCode,
                snapshot.FromWarehouseId,
                snapshot.ToWarehouseId,
                snapshot.TransferDate,
                snapshot.ExpectedArrivalAt,
                snapshot.TransporterUserId,
                snapshot.TransporterPhone,
                snapshot.Notes,
                Lines = snapshot.Lines.Select(l => new
                {
                    l.ProductId,
                    l.UnitId,
                    l.Quantity,
                    Serials = l.SerialNumbers.OrderBy(s => s)
                })
            });

            if (snapshot.Id > 0)
            {
                var existingOp = await CheckOperationReplayAsync(db, operationId, "SaveDraft", existing!.Id, userId, cancellationToken, payloadFingerprint);
                if (existingOp != null)
                {
                    return (existing.Id, existing.DocumentCode, existing.RowVersion);
                }

                if (existing.Status != StockTransferStatus.Draft.ToString() && existing.Status != "Draft")
                {
                    throw new InventoryDomainException("Only draft documents can be edited.");
                }
            }
            else
            {
                var existingOp = await CheckOperationReplayAsync(db, operationId, "SaveDraft", 0, userId, cancellationToken, payloadFingerprint);
                if (existingOp != null)
                {
                    var replayed = await db.StockTransfers.FirstOrDefaultAsync(t => t.Id == existingOp.EntityId, cancellationToken);
                    if (replayed != null)
                    {
                        return (replayed.Id, replayed.DocumentCode, replayed.RowVersion);
                    }
                }
            }

            var duplicateDocument = await db.StockTransfers
                .Where(transfer => transfer.DocumentCode == snapshot.DocumentCode && transfer.Id != snapshot.Id)
                .Select(transfer => transfer.Id)
                .AnyAsync(cancellationToken);
            if (duplicateDocument)
            {
                throw new InventoryDomainException("Mã phiếu chuyển kho đã tồn tại.");
            }

            if (snapshot.FromWarehouseId == snapshot.ToWarehouseId)
            {
                throw new InventoryDomainException("Kho đi và kho đến không được trùng nhau.");
            }

            if (snapshot.Lines.Length == 0)
            {
                throw new InventoryDomainException("Phiếu chuyển kho phải có ít nhất một mặt hàng.");
            }

            var productIds = snapshot.Lines.Select(l => l.ProductId).Distinct().ToList();
            var productsForConversion = await db.Products
                .Where(p => productIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, cancellationToken);
            var productUnits = await db.ProductUnits
                .Where(pu => productIds.Contains(pu.ProductId))
                .ToDictionaryAsync(pu => (pu.ProductId, pu.UnitId), cancellationToken);

            var recalculatedLines = new SaveDraftLineSnapshot[snapshot.Lines.Length];
            for (int i = 0; i < snapshot.Lines.Length; i++)
            {
                var line = snapshot.Lines[i];
                if (!productsForConversion.TryGetValue(line.ProductId, out var productForConv))
                {
                    throw new InventoryDomainException("Sản phẩm không tồn tại.");
                }

                decimal conversionFactor;
                if (productUnits.TryGetValue((line.ProductId, line.UnitId), out var pu))
                {
                    conversionFactor = pu.ConversionFactor;
                }
                else if (line.UnitId == productForConv.DefaultUnitId)
                {
                    conversionFactor = 1m;
                }
                else
                {
                    throw new InventoryDomainException($"Không tìm thấy đơn vị tính {line.UnitId} cho hàng hóa {line.ProductId}.");
                }

                var actualBaseQuantity = line.Quantity * conversionFactor;

                if (line.Quantity <= 0)
                {
                    throw new InventoryDomainException("Số lượng chuyển kho phải lớn hơn 0.");
                }

                if (productForConv.IsSerialTracked)
                {
                    if (actualBaseQuantity % 1 != 0)
                    {
                        throw new InventoryDomainException($"Hàng hóa {productForConv.DisplayName} yêu cầu quản lý serial nhưng số lượng quy đổi ({actualBaseQuantity}) không phải là số nguyên.");
                    }
                    if (line.SerialNumbers.Length != (int)actualBaseQuantity)
                    {
                        throw new InventoryDomainException($"Hàng hóa {productForConv.DisplayName} yêu cầu chọn đúng {actualBaseQuantity} serial.");
                    }
                }

                recalculatedLines[i] = line with { BaseQuantity = actualBaseQuantity };
            }

            snapshot = snapshot with { Lines = recalculatedLines };

            if (snapshot.Id > 0)
            {
                var beforeJson = Serialize(existing!);

                db.Entry(existing!).Property(item => item.RowVersion).OriginalValue = snapshot.RowVersion;

                existing!.DocumentCode = snapshot.DocumentCode;
                existing.FromWarehouseId = snapshot.FromWarehouseId;
                existing.ToWarehouseId = snapshot.ToWarehouseId;
                existing.TransferDate = snapshot.TransferDate;
                existing.Notes = snapshot.Notes;
                existing.TransporterUserId = snapshot.TransporterUserId;
                existing.TransporterPhone = snapshot.TransporterPhone;
                existing.ExpectedArrivalAt = snapshot.ExpectedArrivalAt;
                existing.UpdatedBy = userId;
                existing.UpdatedAt = DateTime.UtcNow;

                db.StockTransferLines.RemoveRange(existing.Lines);
                existing.Lines = await BuildStockTransferLinesAsync(db, snapshot.Lines, snapshot.FromWarehouseId, cancellationToken);

                RecordOperation(db, operationId, "SaveDraft", existing.Id, existing.RowVersion, userId, payloadFingerprint: payloadFingerprint);
                AddAudit(db, "EditStockTransfer", existing.Id, beforeJson, Serialize(existing), userId);
                await db.SaveChangesAsync(cancellationToken);
                return (existing.Id, existing.DocumentCode, existing.RowVersion);
            }
            else
            {
                var freshStockTransfer = new StockTransfer
                {
                    DocumentCode = snapshot.DocumentCode,
                    FromWarehouseId = snapshot.FromWarehouseId,
                    ToWarehouseId = snapshot.ToWarehouseId,
                    TransferDate = snapshot.TransferDate,
                    Notes = snapshot.Notes,
                    TransporterUserId = snapshot.TransporterUserId,
                    TransporterPhone = snapshot.TransporterPhone,
                    ExpectedArrivalAt = snapshot.ExpectedArrivalAt,
                    Status = StockTransferStatus.Draft.ToString(),
                    CreatedBy = userId,
                    CreatedAt = DateTime.UtcNow,
                    Lines = await BuildStockTransferLinesAsync(db, snapshot.Lines, snapshot.FromWarehouseId, cancellationToken)
                };
                db.StockTransfers.Add(freshStockTransfer);
                await db.SaveChangesAsync(cancellationToken);

                RecordOperation(db, operationId, "SaveDraft", freshStockTransfer.Id, freshStockTransfer.RowVersion, userId, payloadFingerprint: payloadFingerprint);
                AddAudit(db, "CreateStockTransfer", freshStockTransfer.Id, null, Serialize(freshStockTransfer), userId);
                await db.SaveChangesAsync(cancellationToken);
                return (freshStockTransfer.Id, freshStockTransfer.DocumentCode, freshStockTransfer.RowVersion);
            }
        }

        private static async Task<List<StockTransferLine>> BuildStockTransferLinesAsync(
            AppDbContext db,
            SaveDraftLineSnapshot[] lines,
            int fromWarehouseId,
            CancellationToken cancellationToken)
        {
            var result = new List<StockTransferLine>();

            var allSerialsInDoc = lines.SelectMany(l => l.SerialNumbers)
                .Select(QuanLyHangHoa.Helpers.SerialNumberNormalizer.Normalize)
                .Where(s => !string.IsNullOrEmpty(s))
                .ToList();

            if (allSerialsInDoc.Count != allSerialsInDoc.Distinct().Count())
            {
                throw new InventoryDomainException("Một mã Serial không được xuất hiện trên nhiều dòng của cùng một phiếu chuyển.");
            }

            var productIds = lines.Select(l => l.ProductId).Distinct().ToList();
            var products = await db.Products
                .Where(p => productIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, cancellationToken);

            Dictionary<(int ProductId, string SerialNumber), ProductSerial>? serialDict = null;
            if (allSerialsInDoc.Count > 0)
            {
                var serialEntities = await db.ProductSerials
                    .Where(ps => allSerialsInDoc.Contains(ps.SerialNumber) && productIds.Contains(ps.ProductId))
                    .ToListAsync(cancellationToken);

                serialDict = serialEntities
                    .GroupBy(ps => (ps.ProductId, ps.SerialNumber))
                    .ToDictionary(g => g.Key, g => g.First());
            }

            foreach (var l in lines)
            {
                if (!products.TryGetValue(l.ProductId, out var product))
                {
                    throw new InventoryDomainException($"Không tìm thấy hàng hóa #{l.ProductId}.");
                }

                var line = new StockTransferLine
                {
                    ProductId = l.ProductId,
                    UnitId = l.UnitId,
                    Quantity = l.Quantity,
                    BaseQuantity = l.BaseQuantity,
                    SerialSelections = new List<StockTransferLineSerial>()
                };

                if (product.IsSerialTracked)
                {
                    foreach (var sn in l.SerialNumbers)
                    {
                        var normalizedSn = QuanLyHangHoa.Helpers.SerialNumberNormalizer.Normalize(sn);
                        if (string.IsNullOrEmpty(normalizedSn) || serialDict == null || !serialDict.TryGetValue((l.ProductId, normalizedSn), out var ps))
                        {
                            throw new InventoryDomainException($"Serial {sn} không tồn tại trong hệ thống.");
                        }

                        if (ps.CurrentWarehouseId != fromWarehouseId)
                        {
                            throw new InventoryDomainException($"Serial {ps.SerialNumber} không nằm trong kho xuất đã chọn.");
                        }

                        if (ps.CurrentStatus != SerialStatus.InStock.ToString())
                        {
                            throw new InventoryDomainException($"Serial {ps.SerialNumber} không ở trạng thái sẵn sàng trong kho ({ps.CurrentStatus}).");
                        }

                        line.SerialSelections.Add(new StockTransferLineSerial { ProductSerialId = ps.Id });
                    }
                }
                result.Add(line);
            }

            return result;
        }

        public async Task<byte[]> SubmitForApprovalAsync(
            int stockTransferId,
            byte[]? expectedRowVersion,
            int userId,
            Guid operationId,
            CancellationToken cancellationToken = default)
        {
            var rowVersion = SnapshotRowVersion(expectedRowVersion);
            return await _writeExecutor.ExecuteAsync(
                new DatabaseWriteRequest("stock-transfer.submit-for-approval", operationId),
                (db, token) => StageTransferSubmitForApprovalAsync(db, stockTransferId, rowVersion, userId, operationId, token),
                (db, token) => db.StockTransferOperations.AnyAsync(op => op.OperationId == operationId, token),
                cancellationToken: cancellationToken);
        }

        private async Task<byte[]> StageTransferSubmitForApprovalAsync(AppDbContext db, int stockTransferId, byte[] rowVersion, int userId, Guid operationId, CancellationToken cancellationToken)
        {
            var actor = AuthorizationService.RequireFreshActor(db, userId, PermissionAction.CreateStockTransfer);

            var transfer = await db.StockTransfers
                .Include(t => t.Lines)
                    .ThenInclude(l => l.SerialSelections)
                        .ThenInclude(ss => ss.ProductSerial)
                .FirstOrDefaultAsync(t => t.Id == stockTransferId, cancellationToken)
                ?? throw new InventoryDomainException("Không tìm thấy phiếu chuyển kho.");

            EnsureManagementWarehouseAccess(db, userId, transfer.FromWarehouseId, "Kho xuất");

            var existingOp = await CheckOperationReplayAsync(db, operationId, "SubmitForApproval", stockTransferId, userId, cancellationToken);
            if (existingOp != null)
            {
                return transfer.RowVersion;
            }

            var currentStatus = Enum.Parse<StockTransferStatus>(transfer.Status);
            var nextStatus = _lifecycle.Submit(currentStatus);

            if (transfer.Lines.Count == 0)
            {
                throw new InventoryDomainException("Phiếu chuyển kho phải có ít nhất một mặt hàng.");
            }

            if (!transfer.TransporterUserId.HasValue)
            {
                throw new InventoryDomainException("Phiếu chuyển kho phải chỉ định tài xế phụ trách trước khi gửi duyệt.");
            }

            var transporter = await db.AppUsers.FindAsync(new object[] { transfer.TransporterUserId.Value }, cancellationToken);
            if (transporter == null || !transporter.IsActive)
            {
                throw new InventoryDomainException("Tài xế được chỉ định không tồn tại hoặc đã bị vô hiệu hóa.");
            }

            if (string.IsNullOrWhiteSpace(transfer.TransporterPhone))
            {
                throw new InventoryDomainException("Phiếu chuyển kho phải có số điện thoại tài xế trước khi gửi duyệt.");
            }

            if (!transfer.ExpectedArrivalAt.HasValue || transfer.ExpectedArrivalAt.Value <= transfer.TransferDate)
            {
                throw new InventoryDomainException("Thời gian dự kiến đến phải sau ngày chuyển hàng.");
            }

            db.Entry(transfer).Property(t => t.RowVersion).OriginalValue = rowVersion;

            var beforeJson = Serialize(transfer);
            transfer.Status = nextStatus.ToString();
            transfer.UpdatedBy = userId;
            transfer.UpdatedAt = DateTime.UtcNow;

            RecordOperation(db, operationId, "SubmitForApproval", transfer.Id, transfer.RowVersion, userId);
            AddAudit(db, "SubmitStockTransfer", transfer.Id, beforeJson, Serialize(transfer), userId);
            await db.SaveChangesAsync(cancellationToken);
            return transfer.RowVersion;
        }

        public async Task<byte[]> ApproveAsync(int stockTransferId, byte[]? expectedRowVersion, int userId, Guid operationId, CancellationToken cancellationToken = default)
        {
            var rowVersion = SnapshotRowVersion(expectedRowVersion);
            return await _writeExecutor.ExecuteAsync(
                new DatabaseWriteRequest("stock-transfer.approve", operationId),
                (db, token) => StageTransferApproveAsync(db, stockTransferId, rowVersion, userId, operationId, token),
                (db, token) => db.StockTransferOperations.AnyAsync(op => op.OperationId == operationId, token),
                cancellationToken: cancellationToken);
        }

        internal virtual void Approve(int stockTransferId, int userId) =>
            ApproveAsync(stockTransferId, LoadRowVersionAsync(stockTransferId).GetAwaiter().GetResult(), userId, Guid.NewGuid()).GetAwaiter().GetResult();

        private async Task<byte[]> StageTransferApproveAsync(
            AppDbContext db,
            int stockTransferId,
            byte[] rowVersion,
            int userId,
            Guid operationId,
            CancellationToken cancellationToken)
        {
            var actor = AuthorizationService.RequireFreshActor(db, userId, PermissionAction.ApproveStockTransfer);

            var transfer = await db.StockTransfers
                .Include(t => t.Lines)
                    .ThenInclude(l => l.SerialSelections)
                        .ThenInclude(ss => ss.ProductSerial)
                .FirstOrDefaultAsync(t => t.Id == stockTransferId, cancellationToken)
                ?? throw new InventoryDomainException("Không tìm thấy phiếu chuyển kho.");

            EnsureManagementWarehouseAccess(db, userId, transfer.FromWarehouseId, "Kho xuất");

            var existingOp = await CheckOperationReplayAsync(db, operationId, "Approve", stockTransferId, userId, cancellationToken);
            if (existingOp != null)
            {
                return transfer.RowVersion;
            }

            var currentStatus = Enum.Parse<StockTransferStatus>(transfer.Status);
            var nextStatus = _lifecycle.Approve(currentStatus, authorized: true);

            db.Entry(transfer).Property(t => t.RowVersion).OriginalValue = rowVersion;

            var productIds = transfer.Lines.Select(l => l.ProductId).Distinct().ToList();
            var balanceKeys = productIds.Select(pid => (pid, transfer.FromWarehouseId)).ToList();
            await db.StockBalances
                .Where(b => productIds.Contains(b.ProductId) && b.WarehouseId == transfer.FromWarehouseId)
                .ToListAsync(cancellationToken);

            var allSerials = transfer.Lines
                .SelectMany(l => l.SerialSelections)
                .Select(s => s.ProductSerial)
                .Where(s => s != null)
                .ToList();

            var postingService = CreatePostingService(db, balanceKeys, allSerials!);
            var reserveLines = transfer.Lines.Select(line => new ReserveStockTransferLineCommand(
                line.ProductId,
                line.BaseQuantity,
                line.SerialSelections.Select(ss => ss.ProductSerial.SerialNumber).ToList()
            )).ToList();

            postingService.ReserveStockTransfer(new ReserveStockTransferCommand(
                transfer.Id,
                transfer.FromWarehouseId,
                reserveLines,
                userId
            ));

            var beforeJson = Serialize(transfer);
            transfer.Status = nextStatus.ToString();
            transfer.ApprovedBy = userId;
            transfer.ApprovedAt = DateTime.UtcNow;
            transfer.UpdatedBy = userId;
            transfer.UpdatedAt = DateTime.UtcNow;

            RecordOperation(db, operationId, "Approve", transfer.Id, transfer.RowVersion, userId);
            AddAudit(db, "ApproveStockTransfer", transfer.Id, beforeJson, Serialize(transfer), userId);
            await db.SaveChangesAsync(cancellationToken);
            return transfer.RowVersion;
        }

        public async Task<byte[]> RejectAsync(int stockTransferId, byte[]? expectedRowVersion, int userId, string reason, Guid operationId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(reason))
            {
                throw new InventoryDomainException("Lý do từ chối không được để trống.");
            }

            var rowVersion = SnapshotRowVersion(expectedRowVersion);
            return await _writeExecutor.ExecuteAsync(
                new DatabaseWriteRequest("stock-transfer.reject", operationId),
                (db, token) => StageRejectAsync(db, stockTransferId, rowVersion, userId, reason.Trim(), operationId, token),
                (db, token) => db.StockTransferOperations.AnyAsync(op => op.OperationId == operationId, token),
                cancellationToken: cancellationToken);
        }

        internal virtual void Reject(int stockTransferId, int userId, string reason) =>
            RejectAsync(stockTransferId, LoadRowVersionAsync(stockTransferId).GetAwaiter().GetResult(), userId, reason, Guid.NewGuid()).GetAwaiter().GetResult();

        private async Task<byte[]> StageRejectAsync(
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
                throw new InventoryDomainException("Lý do từ chối không được để trống.");
            }

            var actor = AuthorizationService.RequireFreshActor(db, userId, PermissionAction.ApproveStockTransfer);

            var payloadFingerprint = ComputePayloadFingerprint(new { reason = reason.Trim() });

            var transfer = await db.StockTransfers
                .Include(t => t.Lines)
                    .ThenInclude(l => l.SerialSelections)
                        .ThenInclude(ss => ss.ProductSerial)
                .FirstOrDefaultAsync(t => t.Id == stockTransferId, cancellationToken)
                ?? throw new InventoryDomainException("Không tìm thấy phiếu chuyển kho.");

            EnsureManagementWarehouseAccess(db, userId, transfer.FromWarehouseId, "Kho xuất");

            var existingOp = await CheckOperationReplayAsync(db, operationId, "Reject", stockTransferId, userId, cancellationToken, payloadFingerprint);
            if (existingOp != null)
            {
                return transfer.RowVersion;
            }

            var currentStatus = Enum.Parse<StockTransferStatus>(transfer.Status);
            var nextStatus = _lifecycle.Reject(currentStatus);

            db.Entry(transfer).Property(t => t.RowVersion).OriginalValue = rowVersion;

            var beforeJson = Serialize(transfer);
            transfer.Status = nextStatus.ToString();
            transfer.RejectionReason = reason.Trim();
            transfer.RejectedBy = userId;
            transfer.RejectedAt = DateTime.UtcNow;
            transfer.UpdatedBy = userId;
            transfer.UpdatedAt = DateTime.UtcNow;

            RecordOperation(db, operationId, "Reject", transfer.Id, transfer.RowVersion, userId, payloadFingerprint: payloadFingerprint);
            AddAudit(db, "RejectStockTransfer", transfer.Id, beforeJson, Serialize(transfer), userId);
            await db.SaveChangesAsync(cancellationToken);
            return transfer.RowVersion;
        }

        public async Task<byte[]> CancelAsync(int stockTransferId, byte[]? expectedRowVersion, int userId, string reason, Guid operationId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(reason))
            {
                throw new InventoryDomainException("Lý do hủy phiếu không được để trống.");
            }

            var rowVersion = SnapshotRowVersion(expectedRowVersion);
            return await _writeExecutor.ExecuteAsync(
                new DatabaseWriteRequest("stock-transfer.cancel", operationId),
                (db, token) => StageCancelAsync(db, stockTransferId, rowVersion, userId, reason.Trim(), operationId, token),
                (db, token) => db.StockTransferOperations.AnyAsync(op => op.OperationId == operationId, token),
                cancellationToken: cancellationToken);
        }

        internal virtual void Cancel(int stockTransferId, int userId, string reason) =>
            CancelAsync(stockTransferId, LoadRowVersionAsync(stockTransferId).GetAwaiter().GetResult(), userId, reason, Guid.NewGuid()).GetAwaiter().GetResult();

        private async Task<byte[]> StageCancelAsync(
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
                throw new InventoryDomainException("Lý do hủy phiếu không được để trống.");
            }

            var payloadFingerprint = ComputePayloadFingerprint(new { reason = reason.Trim() });

            var transfer = await db.StockTransfers
                .Include(t => t.Lines)
                    .ThenInclude(l => l.SerialSelections)
                        .ThenInclude(ss => ss.ProductSerial)
                .FirstOrDefaultAsync(t => t.Id == stockTransferId, cancellationToken)
                ?? throw new InventoryDomainException("Không tìm thấy phiếu chuyển kho.");

            if (transfer.Status != StockTransferStatus.Approved.ToString())
            {
                throw new InventoryDomainException("Chỉ có thể hủy phiếu chuyển kho đã được duyệt.");
            }

            AuthorizationService.RequireFreshActor(db, userId, PermissionAction.ApproveStockTransfer);

            EnsureManagementWarehouseAccess(db, userId, transfer.FromWarehouseId, "Kho xuất");

            var existingOp = await CheckOperationReplayAsync(db, operationId, "Cancel", stockTransferId, userId, cancellationToken, payloadFingerprint);
            if (existingOp != null)
            {
                return transfer.RowVersion;
            }

            var currentStatus = Enum.Parse<StockTransferStatus>(transfer.Status);
            var nextStatus = _lifecycle.Cancel(currentStatus);

            db.Entry(transfer).Property(t => t.RowVersion).OriginalValue = rowVersion;

            if (transfer.Status == StockTransferStatus.Approved.ToString())
            {
                var productIds = transfer.Lines.Select(l => l.ProductId).Distinct().ToList();
                var balanceKeys = productIds.Select(pid => (pid, transfer.FromWarehouseId)).ToList();
                await db.StockBalances
                    .Where(b => productIds.Contains(b.ProductId) && b.WarehouseId == transfer.FromWarehouseId)
                    .ToListAsync(cancellationToken);

                var allSerials = transfer.Lines
                    .SelectMany(l => l.SerialSelections)
                    .Select(s => s.ProductSerial)
                    .Where(s => s != null)
                    .ToList();

                var postingService = CreatePostingService(db, balanceKeys, allSerials!);
                var releaseLines = transfer.Lines.Select(line => new ReserveStockTransferLineCommand(
                    line.ProductId,
                    line.BaseQuantity,
                    line.SerialSelections.Select(ss => ss.ProductSerial.SerialNumber).ToList()
                )).ToList();

                postingService.ReleaseStockTransferReservation(new ReleaseStockTransferReservationCommand(
                    transfer.Id,
                    transfer.FromWarehouseId,
                    releaseLines,
                    userId
                ));
            }

            var beforeJson = Serialize(transfer);
            transfer.Status = nextStatus.ToString();
            transfer.CancellationReason = reason.Trim();
            transfer.CancelledBy = userId;
            transfer.CancelledAt = DateTime.UtcNow;
            transfer.UpdatedBy = userId;
            transfer.UpdatedAt = DateTime.UtcNow;

            RecordOperation(db, operationId, "Cancel", transfer.Id, transfer.RowVersion, userId, payloadFingerprint: payloadFingerprint);
            AddAudit(db, "CancelStockTransfer", transfer.Id, beforeJson, Serialize(transfer), userId);
            await db.SaveChangesAsync(cancellationToken);
            return transfer.RowVersion;
        }

        public async Task DeleteAsync(int stockTransferId, byte[]? expectedRowVersion, int userId, Guid operationId, CancellationToken cancellationToken = default)
        {
            var rowVersion = SnapshotRowVersion(expectedRowVersion);
            await _writeExecutor.ExecuteAsync(
                new DatabaseWriteRequest("stock-transfer.delete", operationId),
                (db, token) => StageTransferDeleteAsync(db, stockTransferId, rowVersion, userId, operationId, token),
                async (db, token) => (operationId != Guid.Empty && await db.StockTransferOperations.AnyAsync(op => op.OperationId == operationId, token)) || !await db.StockTransfers.AnyAsync(t => t.Id == stockTransferId, token),
                cancellationToken: cancellationToken);
        }

        internal virtual void Delete(int stockTransferId, int userId) =>
            DeleteAsync(stockTransferId, LoadRowVersionAsync(stockTransferId).GetAwaiter().GetResult(), userId, Guid.NewGuid()).GetAwaiter().GetResult();

        private async Task StageTransferDeleteAsync(
            AppDbContext db,
            int stockTransferId,
            byte[] expectedRowVersion,
            int userId,
            Guid operationId,
            CancellationToken cancellationToken)
        {
            var actor = AuthorizationService.RequireFreshActor(db, userId, PermissionAction.CreateStockTransfer);

            // Check replay BEFORE loading entity — after successful delete, entity no longer exists
            var existingOp = await CheckOperationReplayAsync(db, operationId, "Delete", stockTransferId, userId, cancellationToken);
            if (existingOp != null)
            {
                return;
            }

            var transfer = await db.StockTransfers
                .Include(t => t.Lines)
                .FirstOrDefaultAsync(t => t.Id == stockTransferId, cancellationToken)
                ?? throw new InventoryDomainException("Không tìm thấy phiếu chuyển kho.");

            EnsureManagementWarehouseAccess(db, userId, transfer.FromWarehouseId, "Kho xuất");

            if (transfer.Status != StockTransferStatus.Draft.ToString())
            {
                throw new InventoryDomainException("Chỉ có thể xóa phiếu ở trạng thái nháp.");
            }

            db.Entry(transfer).Property(t => t.RowVersion).OriginalValue = expectedRowVersion;

            var beforeJson = Serialize(transfer);
            db.StockTransferLines.RemoveRange(transfer.Lines);
            db.StockTransfers.Remove(transfer);
            RecordOperation(db, operationId, "Delete", transfer.Id, null, userId);
            AddAudit(db, "DeleteStockTransfer", transfer.Id, beforeJson, null, userId);
            await db.SaveChangesAsync(cancellationToken);
        }
    }
}
