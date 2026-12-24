using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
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
        public async Task<int> RecordIncidentAsync(
            int stockTransferId,
            int recordedByUserId,
            RecordIncidentRequest request,
            Guid operationId,
            byte[] expectedTransferRowVersion,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            if (expectedTransferRowVersion == null || expectedTransferRowVersion.Length == 0)
            {
                throw new ArgumentException("RowVersion của phiếu chuyển kho là bắt buộc khi báo cáo sự cố.", nameof(expectedTransferRowVersion));
            }
            return await _writeExecutor.ExecuteAsync(
                new DatabaseWriteRequest("stock-transfer.record-incident", operationId),
                (db, token) => StageRecordIncidentAsync(db, stockTransferId, recordedByUserId, request, expectedTransferRowVersion, operationId, token),
                (db, token) => db.StockTransferOperations.AnyAsync(op => op.OperationId == operationId, token),
                cancellationToken: cancellationToken);
        }

        private async Task<int> StageRecordIncidentAsync(
            AppDbContext db,
            int stockTransferId,
            int recordedByUserId,
            RecordIncidentRequest request,
            byte[] expectedTransferRowVersion,
            Guid operationId,
            CancellationToken cancellationToken)
        {
            var actor = AuthorizationService.RequireFreshActor(db, recordedByUserId, PermissionAction.ManageTransferIncident);

            var transfer = await db.StockTransfers
                .Include(t => t.Lines)
                    .ThenInclude(l => l.Product)
                .Include(t => t.Lines)
                    .ThenInclude(l => l.SerialSelections)
                        .ThenInclude(ss => ss.ProductSerial)
                .FirstOrDefaultAsync(t => t.Id == stockTransferId, cancellationToken)
                ?? throw new InventoryDomainException("Không tìm thấy phiếu chuyển kho.");

            EnsureEitherPhysicalWarehouseActionAccess(db, recordedByUserId, transfer.FromWarehouseId, transfer.ToWarehouseId);

            var payloadFingerprint = ComputePayloadFingerprint(new
            {
                Type = request.Type.ToString(),
                request.OccurredAt,
                request.Description,
                request.ReportedTransporterUserId,
                Lines = request.Lines?.Select(l => new
                {
                    l.StockTransferLineId,
                    l.BaseQuantity,
                    SerialIds = l.IncidentLineSerialIds?.OrderBy(id => id)
                }),
                Attachments = request.Attachments?.Select(att => new
                {
                    att.FileName,
                    att.MediaType,
                    ByteLength = att.Content?.Length ?? 0,
                    Sha256 = att.Content != null ? Convert.ToHexString(SHA256.HashData(att.Content)) : string.Empty
                })
            });

            var existingOp = await CheckOperationReplayAsync(db, operationId, "RecordIncident", stockTransferId, recordedByUserId, cancellationToken, payloadFingerprint);
            if (existingOp != null)
            {
                var existingIncident = await db.StockTransferIncidents
                    .FirstOrDefaultAsync(i => i.OperationId == operationId && i.StockTransferId == stockTransferId, cancellationToken);
                if (existingIncident != null)
                {
                    return existingIncident.Id;
                }
            }

            if (transfer.Status != StockTransferStatus.InTransit.ToString() &&
                transfer.Status != StockTransferStatus.PartiallyReceived.ToString())
            {
                throw new InventoryDomainException("Chỉ có thể ghi nhận sự cố cho phiếu đang vận chuyển hoặc nhận một phần.");
            }

            if (expectedTransferRowVersion != null && expectedTransferRowVersion.Length > 0)
            {
                var rowVersion = SnapshotRowVersion(expectedTransferRowVersion);
                db.Entry(transfer).Property(t => t.RowVersion).OriginalValue = rowVersion;
            }
            // P1: Cập nhật trường của parent để EF Core phát sinh câu lệnh UPDATE StockTransfer ... WHERE RowVersion = @rowVersion
            transfer.UpdatedAt = DateTime.UtcNow;
            transfer.UpdatedBy = recordedByUserId;

            if (request.Lines == null || request.Lines.Count == 0)
            {
                throw new InventoryDomainException("Biên bản sự cố phải có ít nhất một mặt hàng.");
            }

            var inTransitWarehouse = await db.Warehouses
                .FirstOrDefaultAsync(w => w.Kind == WarehouseKind.InTransit.ToString(), cancellationToken)
                ?? throw new InventoryDomainException("Không tìm thấy kho trung chuyển hệ thống.");

            if (request.Type == TransferIncidentType.Damaged)
            {
                if (request.Attachments == null || request.Attachments.Count == 0)
                {
                    throw new InventoryDomainException("Sự cố hàng hỏng bắt buộc phải đính kèm ít nhất 1 ảnh hiện trường.");
                }
            }

            if (request.Type == TransferIncidentType.Lost)
            {
                if (string.IsNullOrWhiteSpace(request.Description))
                {
                    throw new InventoryDomainException("Sự cố mất hàng bắt buộc phải có mô tả chi tiết.");
                }
            }

            if (request.Attachments != null)
            {
                if (request.Attachments.Count > 5)
                {
                    throw new InventoryDomainException("Chỉ được đính kèm tối đa 5 ảnh bằng chứng.");
                }

                foreach (var att in request.Attachments)
                {
                    if (att.Content == null || att.Content.Length == 0)
                    {
                        throw new InventoryDomainException("Tệp đính kèm không có nội dung.");
                    }

                    if (att.Content.Length > 5 * 1024 * 1024)
                    {
                        throw new InventoryDomainException($"Dung lượng ảnh '{att.FileName}' vượt quá giới hạn cho phép (tối đa 5 MB).");
                    }

                    var isJpeg = att.Content.Length >= 3 && att.Content[0] == 0xFF && att.Content[1] == 0xD8 && att.Content[2] == 0xFF;
                    var isPng = att.Content.Length >= 4 && att.Content[0] == 0x89 && att.Content[1] == 0x50 && att.Content[2] == 0x4E && att.Content[3] == 0x47;

                    if (!isJpeg && !isPng)
                    {
                        throw new InventoryDomainException($"Tệp ảnh '{att.FileName}' không đúng định dạng hợp lệ (chỉ chấp nhận JPEG hoặc PNG).");
                    }
                }
            }

            if (!transfer.TransporterUserId.HasValue)
            {
                throw new InventoryDomainException("Phiếu chuyển kho chưa chỉ định tài xế phụ trách.");
            }

            if (request.ReportedTransporterUserId != transfer.TransporterUserId.Value)
            {
                throw new InventoryDomainException("Người vận chuyển báo cáo sự cố không khớp với tài xế phụ trách phiếu chuyển.");
            }

            var transporterUser = await db.AppUsers.FindAsync(new object[] { request.ReportedTransporterUserId }, cancellationToken)
                ?? throw new InventoryDomainException("Tài xế báo cáo sự cố không tồn tại.");

            if (!transporterUser.IsActive)
            {
                throw new InventoryDomainException("Tài khoản tài xế báo cáo sự cố đang bị khóa.");
            }

            var incident = new StockTransferIncident
            {
                StockTransferId = transfer.Id,
                Type = request.Type.ToString(),
                ReportedTransporterUserId = request.ReportedTransporterUserId,
                RecordedByUserId = recordedByUserId,
                RecordedAt = DateTime.UtcNow,
                OccurredAt = request.OccurredAt,
                Description = request.Description,
                Status = TransferIncidentStatus.Pending.ToString(),
                OperationId = operationId == Guid.Empty ? null : operationId
            };
            db.StockTransferIncidents.Add(incident);
            var reqLineIds = request.Lines.Select(l => l.StockTransferLineId).ToList();
            if (reqLineIds.Distinct().Count() != reqLineIds.Count)
            {
                throw new InventoryDomainException("Biên bản sự cố không được chứa các dòng chi tiết trùng lặp cho cùng một mặt hàng.");
            }

            var allRequestedSerialIds = request.Lines
                .Where(l => l.IncidentLineSerialIds != null)
                .SelectMany(l => l.IncidentLineSerialIds!)
                .ToList();
            if (allRequestedSerialIds.Distinct().Count() != allRequestedSerialIds.Count)
            {
                throw new InventoryDomainException("Một mã Serial không được xuất hiện trên nhiều dòng sự cố.");
            }

            var transferLineIds = transfer.Lines.Select(l => l.Id).ToList();

            var receivedRaw = await db.StockTransferReceiptLines
                .AsNoTracking()
                .Where(rl => transferLineIds.Contains(rl.StockTransferLineId))
                .Select(rl => new { rl.StockTransferLineId, rl.BaseQuantity })
                .ToListAsync(cancellationToken);

            var receivedGrouped = receivedRaw
                .GroupBy(rl => rl.StockTransferLineId)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.BaseQuantity));

            var previousIncidentsRaw = await db.StockTransferIncidentLines
                .AsNoTracking()
                .Where(il => transferLineIds.Contains(il.StockTransferLineId) && il.Incident.Status != TransferIncidentStatus.Rejected.ToString())
                .Select(il => new { il.StockTransferLineId, il.BaseQuantity })
                .ToListAsync(cancellationToken);

            var previousIncidentsGrouped = previousIncidentsRaw
                .GroupBy(il => il.StockTransferLineId)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.BaseQuantity));

            var requestedSerialsDict = allRequestedSerialIds.Count > 0
                ? await db.StockTransferLineSerials
                    .Include(ls => ls.ProductSerial)
                    .Where(ls => allRequestedSerialIds.Contains(ls.Id))
                    .ToDictionaryAsync(ls => ls.Id, cancellationToken)
                : new Dictionary<int, StockTransferLineSerial>();

            var activeIncidentSerialIds = allRequestedSerialIds.Count > 0
                ? (await db.StockTransferIncidentSerials
                    .AsNoTracking()
                    .Where(s => allRequestedSerialIds.Contains(s.StockTransferLineSerialId) &&
                                s.IncidentLine.Incident.Status != TransferIncidentStatus.Rejected.ToString())
                    .Select(s => s.StockTransferLineSerialId)
                    .ToListAsync(cancellationToken)).ToHashSet()
                : new HashSet<int>();

            foreach (var reqLine in request.Lines)
            {
                if (reqLine.BaseQuantity <= 0)
                {
                    throw new InventoryDomainException("Số lượng sự cố phải lớn hơn 0.");
                }

                var transferLine = transfer.Lines.FirstOrDefault(l => l.Id == reqLine.StockTransferLineId)
                    ?? throw new InventoryDomainException($"Dòng chuyển kho id {reqLine.StockTransferLineId} không thuộc phiếu này.");

                receivedGrouped.TryGetValue(transferLine.Id, out var alreadyReceived);
                previousIncidentsGrouped.TryGetValue(transferLine.Id, out var previousIncidents);

                var remainingInTransit = transferLine.BaseQuantity - alreadyReceived - previousIncidents;
                if (reqLine.BaseQuantity > remainingInTransit)
                {
                    throw new InventoryDomainException($"Số lượng sự cố ({reqLine.BaseQuantity}) vượt quá số lượng đang vận chuyển còn lại ({remainingInTransit}) của sản phẩm {transferLine.Product.DisplayName}.");
                }

                var incidentLine = new StockTransferIncidentLine
                {
                    Incident = incident,
                    StockTransferLineId = transferLine.Id,
                    BaseQuantity = reqLine.BaseQuantity
                };
                incident.Lines.Add(incidentLine);

                if (transferLine.Product.IsSerialTracked)
                {
                    if (reqLine.BaseQuantity != decimal.Truncate(reqLine.BaseQuantity))
                    {
                        throw new InventoryDomainException($"Hàng hóa {transferLine.Product.DisplayName} quản lý theo serial yêu cầu số lượng nguyên.");
                    }

                    var selectedLineSerialIds = reqLine.IncidentLineSerialIds ?? Array.Empty<int>();
                    if (selectedLineSerialIds.Count != (int)reqLine.BaseQuantity)
                    {
                        throw new InventoryDomainException($"Hàng hóa {transferLine.Product.DisplayName} yêu cầu chọn đúng {reqLine.BaseQuantity} serial khi báo sự cố.");
                    }

                    if (selectedLineSerialIds.Distinct().Count() != selectedLineSerialIds.Count)
                    {
                        throw new InventoryDomainException("Danh sách serial sự cố có chứa mã trùng lặp.");
                    }

                    if (selectedLineSerialIds.Any(id => activeIncidentSerialIds.Contains(id)))
                    {
                        throw new InventoryDomainException("Một số serial đã được ghi nhận trong biên bản sự cố khác.");
                    }

                    foreach (var serialId in selectedLineSerialIds)
                    {
                        if (!requestedSerialsDict.TryGetValue(serialId, out var ls))
                        {
                            throw new InventoryDomainException("Một số serial sự cố không tồn tại.");
                        }

                        if (ls.StockTransferLineId != transferLine.Id)
                        {
                            throw new InventoryDomainException($"Serial {ls.ProductSerial.SerialNumber} không thuộc dòng chuyển kho này.");
                        }

                        if (ls.ProductSerial.CurrentStatus != SerialStatus.InTransit.ToString() ||
                            ls.ProductSerial.CurrentWarehouseId != inTransitWarehouse.Id)
                        {
                            throw new InventoryDomainException($"Serial {ls.ProductSerial.SerialNumber} không ở trạng thái InTransit tại kho trung chuyển.");
                        }

                        incidentLine.Serials.Add(new StockTransferIncidentSerial
                        {
                            IncidentLine = incidentLine,
                            StockTransferLineSerialId = ls.Id
                        });
                    }
                }
            }

            if (request.Attachments != null)
            {
                foreach (var att in request.Attachments)
                {
                    using var sha = System.Security.Cryptography.SHA256.Create();
                    var hashBytes = sha.ComputeHash(att.Content);
                    var sha256 = Convert.ToHexString(hashBytes).ToLowerInvariant();

                    incident.Attachments.Add(new StockTransferIncidentAttachment
                    {
                        Incident = incident,
                        FileName = att.FileName,
                        MediaType = att.MediaType,
                        Content = att.Content,
                        ByteLength = att.Content.Length,
                        Sha256 = sha256,
                        UploadedBy = recordedByUserId,
                        UploadedAt = DateTime.UtcNow
                    });
                }
            }

            await db.SaveChangesAsync(cancellationToken);
            RecordOperation(db, operationId, "RecordIncident", transfer.Id, null, recordedByUserId, payloadFingerprint: payloadFingerprint, resultJson: incident.Id.ToString());
            AddAudit(db, "RecordStockTransferIncident", transfer.Id, null, JsonSerializer.Serialize(new { incident.Id, incident.StockTransferId, incident.Type, incident.Status }), recordedByUserId);
            await db.SaveChangesAsync(cancellationToken);
            return incident.Id;
        }

        public async Task ApproveIncidentAsync(
            int incidentId,
            int approvedByUserId,
            Guid operationId,
            byte[] expectedIncidentRowVersion,
            byte[] expectedTransferRowVersion,
            CancellationToken cancellationToken = default)
        {
            if (expectedIncidentRowVersion == null || expectedIncidentRowVersion.Length == 0)
            {
                throw new ArgumentException("RowVersion của biên bản sự cố là bắt buộc khi duyệt sự cố.", nameof(expectedIncidentRowVersion));
            }
            if (expectedTransferRowVersion == null || expectedTransferRowVersion.Length == 0)
            {
                throw new ArgumentException("RowVersion của phiếu chuyển kho là bắt buộc khi duyệt sự cố.", nameof(expectedTransferRowVersion));
            }
            await _writeExecutor.ExecuteAsync(
                new DatabaseWriteRequest("stock-transfer.approve-incident", operationId),
                (db, token) => StageApproveIncidentAsync(db, incidentId, approvedByUserId, expectedIncidentRowVersion, expectedTransferRowVersion, operationId, token),
                (db, token) => db.StockTransferOperations.AnyAsync(op => op.OperationId == operationId, token),
                cancellationToken: cancellationToken);
        }

        private async Task<bool> StageApproveIncidentAsync(
            AppDbContext db,
            int incidentId,
            int approvedByUserId,
            byte[] expectedIncidentRowVersion,
            byte[] expectedTransferRowVersion,
            Guid operationId,
            CancellationToken cancellationToken)
        {
            var actor = AuthorizationService.RequireFreshActor(db, approvedByUserId, PermissionAction.ApproveStockTransfer);

            var incident = await db.StockTransferIncidents
                .Include(i => i.StockTransfer)
                .Include(i => i.Lines)
                    .ThenInclude(l => l.Serials)
                        .ThenInclude(s => s.TransferLineSerial)
                            .ThenInclude(ls => ls.ProductSerial)
                .Include(i => i.Lines)
                    .ThenInclude(l => l.StockTransferLine)
                .FirstOrDefaultAsync(i => i.Id == incidentId, cancellationToken)
                ?? throw new InventoryDomainException("Không tìm thấy biên bản sự cố.");

            EnsureEitherPhysicalWarehouseActionAccess(db, approvedByUserId, incident.StockTransfer.FromWarehouseId, incident.StockTransfer.ToWarehouseId);

            var existingOp = await CheckOperationReplayAsync(db, operationId, "ApproveIncident", incidentId, approvedByUserId, cancellationToken);
            if (existingOp != null)
            {
                return true;
            }

            if (incident.Status != TransferIncidentStatus.Pending.ToString())
            {
                throw new InventoryDomainException("Chỉ có thể duyệt sự cố đang ở trạng thái chờ duyệt.");
            }

            if (incident.StockTransfer.Status != StockTransferStatus.InTransit.ToString() &&
                incident.StockTransfer.Status != StockTransferStatus.PartiallyReceived.ToString())
            {
                throw new InventoryDomainException("Chỉ có thể duyệt sự cố cho phiếu đang vận chuyển hoặc nhận một phần.");
            }

            var inTransitWarehouse = await db.Warehouses
                .FirstOrDefaultAsync(w => w.Kind == WarehouseKind.InTransit.ToString(), cancellationToken)
                ?? throw new InventoryDomainException("Không tìm thấy kho trung chuyển hệ thống.");

            Warehouse? defectiveArea = null;
            if (incident.Type == TransferIncidentType.Damaged.ToString())
            {
                defectiveArea = await db.Warehouses
                    .FirstOrDefaultAsync(w => w.Kind == WarehouseKind.DefectiveArea.ToString() && w.ParentWarehouseId == incident.StockTransfer.ToWarehouseId, cancellationToken);
                if (defectiveArea == null)
                {
                    var destWh = await db.Warehouses.FindAsync(new object[] { incident.StockTransfer.ToWarehouseId }, cancellationToken);
                    defectiveArea = new Warehouse
                    {
                        WarehouseCode = $"DEF_{destWh?.WarehouseCode ?? incident.StockTransfer.ToWarehouseId.ToString()}",
                        DisplayName = $"Khu hàng lỗi - {destWh?.DisplayName ?? ""}",
                        Kind = WarehouseKind.DefectiveArea.ToString(),
                        ParentWarehouseId = incident.StockTransfer.ToWarehouseId,
                        IsDefault = false,
                        IsActive = true
                    };
                    db.Warehouses.Add(defectiveArea);
                    await db.SaveChangesAsync(cancellationToken);
                }
            }

            var incidentPostingLines = new List<PostStockTransferIncidentLineCommand>();
            foreach (var line in incident.Lines)
            {
                var serialNumbers = line.Serials.Select(s => s.TransferLineSerial.ProductSerial.SerialNumber).ToList();
                incidentPostingLines.Add(new PostStockTransferIncidentLineCommand(
                    line.StockTransferLine.ProductId,
                    line.BaseQuantity,
                    serialNumbers
                ));
            }

            var productIds = incident.Lines.Select(l => l.StockTransferLine.ProductId).Distinct().ToList();
            await db.Products
                .Where(p => productIds.Contains(p.Id))
                .ToListAsync(cancellationToken);

            var warehouseIds = new List<int> { inTransitWarehouse.Id };
            if (defectiveArea != null)
            {
                warehouseIds.Add(defectiveArea.Id);
            }

            var balanceKeys = productIds.SelectMany(pid => warehouseIds.Select(wid => (pid, wid))).ToList();
            await db.StockBalances
                .Where(b => productIds.Contains(b.ProductId) && warehouseIds.Contains(b.WarehouseId))
                .ToListAsync(cancellationToken);

            var allSerials = incident.Lines
                .SelectMany(l => l.Serials)
                .Select(s => s.TransferLineSerial?.ProductSerial)
                .Where(s => s != null)
                .ToList();

            var postingService = CreatePostingService(db, balanceKeys, allSerials!);
            postingService.PostStockTransferIncident(new PostStockTransferIncidentCommand(
                incident.StockTransferId,
                inTransitWarehouse.Id,
                defectiveArea?.Id,
                Enum.Parse<TransferIncidentType>(incident.Type),
                incidentPostingLines,
                approvedByUserId
            ));

            if (expectedIncidentRowVersion != null && expectedIncidentRowVersion.Length > 0)
            {
                db.Entry(incident).Property(i => i.RowVersion).OriginalValue = expectedIncidentRowVersion;
            }

            incident.Status = TransferIncidentStatus.Approved.ToString();
            incident.ApprovedBy = approvedByUserId;
            incident.ApprovedAt = DateTime.UtcNow;

            var transfer = await db.StockTransfers
                .Include(t => t.Lines)
                .FirstOrDefaultAsync(t => t.Id == incident.StockTransferId, cancellationToken);

            if (transfer != null)
            {
                if (expectedTransferRowVersion != null && expectedTransferRowVersion.Length > 0)
                {
                    db.Entry(transfer).Property(t => t.RowVersion).OriginalValue = expectedTransferRowVersion;
                }

                var allTransferLineIds = transfer.Lines.Select(tl => tl.Id).ToList();

                var receivedInDbRaw = await db.StockTransferReceiptLines
                    .AsNoTracking()
                    .Where(rl => allTransferLineIds.Contains(rl.StockTransferLineId))
                    .Select(rl => new { rl.StockTransferLineId, rl.BaseQuantity })
                    .ToListAsync(cancellationToken);

                var receivedInDbGrouped = receivedInDbRaw
                    .GroupBy(rl => rl.StockTransferLineId)
                    .ToDictionary(g => g.Key, g => g.Sum(x => x.BaseQuantity));

                var incidentInDbRaw = await db.StockTransferIncidentLines
                    .AsNoTracking()
                    .Where(il => allTransferLineIds.Contains(il.StockTransferLineId) && (il.Incident.Status == TransferIncidentStatus.Approved.ToString() || il.StockTransferIncidentId == incidentId))
                    .Select(il => new { il.StockTransferLineId, il.BaseQuantity })
                    .ToListAsync(cancellationToken);

                var incidentInDbGrouped = incidentInDbRaw
                    .GroupBy(il => il.StockTransferLineId)
                    .ToDictionary(g => g.Key, g => g.Sum(x => x.BaseQuantity));

                decimal totalRemaining = 0;
                foreach (var tl in transfer.Lines)
                {
                    receivedInDbGrouped.TryGetValue(tl.Id, out var receivedInDb);
                    incidentInDbGrouped.TryGetValue(tl.Id, out var incidentInDb);

                    var lineRemaining = tl.BaseQuantity - receivedInDb - incidentInDb;
                    if (lineRemaining > 0)
                    {
                        totalRemaining += lineRemaining;
                    }
                }

                var currentStatus = Enum.Parse<StockTransferStatus>(transfer.Status);
                var nextStatus = _lifecycle.ApplyOutcome(currentStatus, hasRemaining: totalRemaining > 0);
                transfer.Status = nextStatus.ToString();
                if (nextStatus == StockTransferStatus.Completed)
                {
                    transfer.CompletedAt = DateTime.UtcNow;
                }

                transfer.UpdatedBy = approvedByUserId;
                transfer.UpdatedAt = DateTime.UtcNow;
            }

            RecordOperation(db, operationId, "ApproveIncident", incident.Id, incident.RowVersion, approvedByUserId);
            AddAudit(db, "ApproveStockTransferIncident", incident.StockTransferId, null, JsonSerializer.Serialize(new { incident.Id }), approvedByUserId);
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }

        public async Task RejectIncidentAsync(
            int incidentId,
            int rejectedByUserId,
            string reason,
            Guid operationId,
            byte[] expectedIncidentRowVersion,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(reason))
            {
                throw new InventoryDomainException("Lý do từ chối sự cố không được để trống.");
            }
            if (expectedIncidentRowVersion == null || expectedIncidentRowVersion.Length == 0)
            {
                throw new ArgumentException("RowVersion của biên bản sự cố là bắt buộc khi từ chối sự cố.", nameof(expectedIncidentRowVersion));
            }

            await _writeExecutor.ExecuteAsync(
                new DatabaseWriteRequest("stock-transfer.reject-incident", operationId),
                (db, token) => StageRejectIncidentAsync(db, incidentId, rejectedByUserId, reason.Trim(), expectedIncidentRowVersion, operationId, token),
                (db, token) => db.StockTransferOperations.AnyAsync(op => op.OperationId == operationId, token),
                cancellationToken: cancellationToken);
        }

        private async Task<bool> StageRejectIncidentAsync(
            AppDbContext db,
            int incidentId,
            int rejectedByUserId,
            string reason,
            byte[] expectedIncidentRowVersion,
            Guid operationId,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(reason))
            {
                throw new InventoryDomainException("Lý do từ chối sự cố không được để trống.");
            }

            var actor = AuthorizationService.RequireFreshActor(db, rejectedByUserId, PermissionAction.ApproveStockTransfer);

            var payloadFingerprint = ComputePayloadFingerprint(new { reason = reason.Trim() });

            var incident = await db.StockTransferIncidents
                .Include(i => i.StockTransfer)
                .FirstOrDefaultAsync(i => i.Id == incidentId, cancellationToken)
                ?? throw new InventoryDomainException("Không tìm thấy biên bản sự cố.");

            EnsureEitherPhysicalWarehouseActionAccess(db, rejectedByUserId, incident.StockTransfer.FromWarehouseId, incident.StockTransfer.ToWarehouseId);

            var existingOp = await CheckOperationReplayAsync(db, operationId, "RejectIncident", incidentId, rejectedByUserId, cancellationToken, payloadFingerprint);
            if (existingOp != null)
            {
                return true;
            }

            if (incident.Status != TransferIncidentStatus.Pending.ToString())
            {
                throw new InventoryDomainException("Chỉ có thể từ chối sự cố đang ở trạng thái chờ duyệt.");
            }

            if (expectedIncidentRowVersion != null && expectedIncidentRowVersion.Length > 0)
            {
                db.Entry(incident).Property(i => i.RowVersion).OriginalValue = expectedIncidentRowVersion;
            }

            incident.Status = TransferIncidentStatus.Rejected.ToString();
            incident.RejectedBy = rejectedByUserId;
            incident.RejectedAt = DateTime.UtcNow;
            incident.RejectionReason = reason.Trim();

            RecordOperation(db, operationId, "RejectIncident", incident.Id, incident.RowVersion, rejectedByUserId, payloadFingerprint: payloadFingerprint);
            AddAudit(db, "RejectStockTransferIncident", incident.StockTransferId, null, JsonSerializer.Serialize(new { incident.Id, reason }), rejectedByUserId);
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
    }
}
