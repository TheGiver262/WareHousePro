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
        public async Task<byte[]> ReceiveAsync(
            int stockTransferId,
            byte[]? expectedRowVersion,
            int userId,
            Guid operationId,
            ReceiveTransferRequest request,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            var rowVersion = SnapshotRowVersion(expectedRowVersion);
            return await _writeExecutor.ExecuteAsync(
                new DatabaseWriteRequest("stock-transfer.receive", operationId),
                (db, token) => StageReceiveAsync(db, stockTransferId, rowVersion, userId, request, operationId, token),
                (db, token) => db.StockTransferOperations.AnyAsync(op => op.OperationId == operationId, token),
                cancellationToken: cancellationToken);
        }

        internal virtual void Receive(int stockTransferId, int userId, ReceiveTransferRequest request) =>
            ReceiveAsync(stockTransferId, LoadRowVersionAsync(stockTransferId).GetAwaiter().GetResult(), userId, Guid.NewGuid(), request).GetAwaiter().GetResult();

        private async Task<byte[]> StageReceiveAsync(
            AppDbContext db,
            int stockTransferId,
            byte[] rowVersion,
            int userId,
            ReceiveTransferRequest request,
            Guid operationId,
            CancellationToken cancellationToken)
        {
            var actor = AuthorizationService.RequireFreshActor(db, userId, PermissionAction.ReceiveStockTransfer);

            var transfer = await db.StockTransfers
                .Include(t => t.Lines)
                    .ThenInclude(l => l.Product)
                .Include(t => t.Lines)
                    .ThenInclude(l => l.SerialSelections)
                        .ThenInclude(ss => ss.ProductSerial)
                .FirstOrDefaultAsync(t => t.Id == stockTransferId, cancellationToken)
                ?? throw new InventoryDomainException("Không tìm thấy phiếu chuyển kho.");

            EnsurePhysicalWarehouseActionAccess(db, userId, transfer.ToWarehouseId, "Kho nhập");

            var payloadFingerprint = ComputePayloadFingerprint(new
            {
                request.Notes,
                Lines = request.Lines?.Select(l => new
                {
                    l.StockTransferLineId,
                    l.BaseQuantity,
                    SerialIds = l.SelectedStockTransferLineSerialIds?.OrderBy(id => id)
                })
            });

            var existingOp = await CheckOperationReplayAsync(db, operationId, "Receive", stockTransferId, userId, cancellationToken, payloadFingerprint);
            if (existingOp != null)
            {
                return transfer.RowVersion;
            }

            if (transfer.Status != StockTransferStatus.InTransit.ToString() &&
                transfer.Status != StockTransferStatus.PartiallyReceived.ToString())
            {
                throw new InventoryDomainException("Chỉ có thể nhận hàng cho phiếu đang vận chuyển hoặc nhận một phần.");
            }

            db.Entry(transfer).Property(t => t.RowVersion).OriginalValue = rowVersion;

            if (request.Lines == null || request.Lines.Count == 0)
            {
                throw new InventoryDomainException("Yêu cầu nhận hàng phải có ít nhất một mặt hàng.");
            }

            var reqLineIds = request.Lines.Select(l => l.StockTransferLineId).ToList();
            if (reqLineIds.Distinct().Count() != reqLineIds.Count)
            {
                throw new InventoryDomainException("Yêu cầu nhận hàng chứa dòng chuyển kho trùng lặp.");
            }

            var allReqSerialIds = request.Lines
                .Where(l => l.SelectedStockTransferLineSerialIds != null)
                .SelectMany(l => l.SelectedStockTransferLineSerialIds!)
                .ToList();
            if (allReqSerialIds.Distinct().Count() != allReqSerialIds.Count)
            {
                throw new InventoryDomainException("Yêu cầu nhận hàng chứa mã serial trùng lặp.");
            }

            var inTransitWarehouse = await db.Warehouses
                .FirstOrDefaultAsync(w => w.Kind == WarehouseKind.InTransit.ToString(), cancellationToken)
                ?? throw new InventoryDomainException("Không tìm thấy kho trung chuyển hệ thống.");

            var beforeJson = Serialize(transfer);

            var receipt = new StockTransferReceipt
            {
                StockTransferId = transfer.Id,
                WarehouseId = transfer.ToWarehouseId,
                ReceivedBy = userId,
                ReceivedAt = DateTime.UtcNow,
                Notes = request.Notes,
                OperationId = operationId == Guid.Empty ? null : operationId
            };
            db.StockTransferReceipts.Add(receipt);

            var receiptPostingLines = new List<PostStockTransferReceiptLineCommand>();

            var transferLineIds = transfer.Lines.Select(l => l.Id).ToList();

            var receivedRaw = await db.StockTransferReceiptLines
                .AsNoTracking()
                .Where(rl => transferLineIds.Contains(rl.StockTransferLineId))
                .Select(rl => new { rl.StockTransferLineId, rl.BaseQuantity })
                .ToListAsync(cancellationToken);

            var receivedGrouped = receivedRaw
                .GroupBy(rl => rl.StockTransferLineId)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.BaseQuantity));

            var incidentsRaw = await db.StockTransferIncidentLines
                .AsNoTracking()
                .Where(il => transferLineIds.Contains(il.StockTransferLineId) && il.Incident.Status != TransferIncidentStatus.Rejected.ToString())
                .Select(il => new { il.StockTransferLineId, il.Incident.Status, il.BaseQuantity })
                .ToListAsync(cancellationToken);

            var approvedIncidentDict = incidentsRaw
                .Where(x => x.Status == TransferIncidentStatus.Approved.ToString())
                .GroupBy(x => x.StockTransferLineId)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.BaseQuantity));

            var pendingIncidentDict = incidentsRaw
                .Where(x => x.Status == TransferIncidentStatus.Pending.ToString())
                .GroupBy(x => x.StockTransferLineId)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.BaseQuantity));

            var allRequestedSerialIds = request.Lines
                .Where(l => l.SelectedStockTransferLineSerialIds != null)
                .SelectMany(l => l.SelectedStockTransferLineSerialIds!)
                .ToList();

            var requestedSerialsDict = allRequestedSerialIds.Count > 0
                ? await db.StockTransferLineSerials
                    .Include(ls => ls.ProductSerial)
                    .Where(ls => allRequestedSerialIds.Contains(ls.Id))
                    .ToDictionaryAsync(ls => ls.Id, cancellationToken)
                : new Dictionary<int, StockTransferLineSerial>();

            var pendingIncidentSerialIds = allRequestedSerialIds.Count > 0
                ? (await db.StockTransferIncidentSerials
                    .AsNoTracking()
                    .Where(s => allRequestedSerialIds.Contains(s.StockTransferLineSerialId) &&
                                s.IncidentLine.Incident.Status == TransferIncidentStatus.Pending.ToString())
                    .Select(s => s.StockTransferLineSerialId)
                    .ToListAsync(cancellationToken)).ToHashSet()
                : new HashSet<int>();

            var alreadyReceivedLineSerialIds = allRequestedSerialIds.Count > 0
                ? (await db.StockTransferReceiptSerials
                    .AsNoTracking()
                    .Where(rs => allRequestedSerialIds.Contains(rs.StockTransferLineSerialId))
                    .Select(rs => rs.StockTransferLineSerialId)
                    .ToListAsync(cancellationToken)).ToHashSet()
                : new HashSet<int>();

            foreach (var reqLine in request.Lines)
            {
                if (reqLine.BaseQuantity <= 0)
                {
                    throw new InventoryDomainException("Số lượng nhận phải lớn hơn 0.");
                }

                var transferLine = transfer.Lines.FirstOrDefault(l => l.Id == reqLine.StockTransferLineId)
                    ?? throw new InventoryDomainException($"Dòng chuyển kho id {reqLine.StockTransferLineId} không thuộc phiếu này.");

                receivedGrouped.TryGetValue(transferLine.Id, out var receivedSoFar);
                approvedIncidentDict.TryGetValue(transferLine.Id, out var incidentSoFar);
                pendingIncidentDict.TryGetValue(transferLine.Id, out var pendingIncidentQty);

                var unreceived = transferLine.BaseQuantity - receivedSoFar - incidentSoFar - pendingIncidentQty;
                if (reqLine.BaseQuantity > unreceived)
                {
                    throw new InventoryDomainException($"Số lượng nhận ({reqLine.BaseQuantity}) vượt quá số lượng khả dụng còn lại ({unreceived}) của sản phẩm {transferLine.Product.DisplayName} (đang có sự cố chờ duyệt giữ {pendingIncidentQty}).");
                }

                var receiptLine = new StockTransferReceiptLine
                {
                    Receipt = receipt,
                    StockTransferLineId = transferLine.Id,
                    BaseQuantity = reqLine.BaseQuantity
                };
                receipt.Lines.Add(receiptLine);

                var lineSerialNumbers = new List<string>();

                if (transferLine.Product.IsSerialTracked)
                {
                    var selectedLineSerialIds = reqLine.SelectedStockTransferLineSerialIds ?? Array.Empty<int>();
                    if (selectedLineSerialIds.Count != (int)reqLine.BaseQuantity)
                    {
                        throw new InventoryDomainException($"Hàng hóa {transferLine.Product.DisplayName} yêu cầu chọn đúng {reqLine.BaseQuantity} serial khi nhận.");
                    }

                    if (selectedLineSerialIds.Distinct().Count() != selectedLineSerialIds.Count)
                    {
                        throw new InventoryDomainException("Danh sách serial nhận có chứa mã trùng lặp.");
                    }

                    if (selectedLineSerialIds.Any(id => pendingIncidentSerialIds.Contains(id)))
                    {
                        throw new InventoryDomainException("Một số serial được chọn đang nằm trong biên bản sự cố chờ duyệt.");
                    }

                    if (selectedLineSerialIds.Any(id => alreadyReceivedLineSerialIds.Contains(id)))
                    {
                        throw new InventoryDomainException("Một số serial đã được nhận trước đó.");
                    }

                    foreach (var serialId in selectedLineSerialIds)
                    {
                        if (!requestedSerialsDict.TryGetValue(serialId, out var ls))
                        {
                            throw new InventoryDomainException("Một số serial được chọn không tồn tại.");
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

                        receiptLine.Serials.Add(new StockTransferReceiptSerial
                        {
                            ReceiptLine = receiptLine,
                            StockTransferLineSerialId = ls.Id
                        });

                        lineSerialNumbers.Add(ls.ProductSerial.SerialNumber);
                    }
                }

                receiptPostingLines.Add(new PostStockTransferReceiptLineCommand(
                    transferLine.ProductId,
                    reqLine.BaseQuantity,
                    lineSerialNumbers
                ));
            }

            // Đột biến tồn kho qua InventoryPostingService
            var productIds = transfer.Lines.Select(l => l.ProductId).Distinct().ToList();
            var balanceKeys = productIds.SelectMany(pid => new[] { (pid, inTransitWarehouse.Id), (pid, transfer.ToWarehouseId) }).ToList();
            await db.StockBalances
                .Where(b => productIds.Contains(b.ProductId) && (b.WarehouseId == inTransitWarehouse.Id || b.WarehouseId == transfer.ToWarehouseId))
                .ToListAsync(cancellationToken);

            var allSerials = transfer.Lines
                .SelectMany(l => l.SerialSelections)
                .Select(s => s.ProductSerial)
                .Where(s => s != null)
                .ToList();

            var postingService = CreatePostingService(db, balanceKeys, allSerials!);
            postingService.PostStockTransferReceipt(new PostStockTransferReceiptCommand(
                transfer.Id,
                inTransitWarehouse.Id,
                transfer.ToWarehouseId,
                receiptPostingLines,
                userId
            ));

            decimal totalRemainingAcrossTransfer = 0;
            var requestLinesDict = request.Lines.ToDictionary(rl => rl.StockTransferLineId, rl => rl.BaseQuantity);
            foreach (var line in transfer.Lines)
            {
                receivedGrouped.TryGetValue(line.Id, out var alreadyReceived);
                requestLinesDict.TryGetValue(line.Id, out var currentReqLineQty);
                approvedIncidentDict.TryGetValue(line.Id, out var incidentSoFar);

                var lineRemaining = line.BaseQuantity - (alreadyReceived + currentReqLineQty) - incidentSoFar;
                if (lineRemaining > 0)
                {
                    totalRemainingAcrossTransfer += lineRemaining;
                }
            }

            var currentStatus = Enum.Parse<StockTransferStatus>(transfer.Status);
            var nextStatus = _lifecycle.ApplyOutcome(currentStatus, hasRemaining: totalRemainingAcrossTransfer > 0);
            transfer.Status = nextStatus.ToString();
            if (nextStatus == StockTransferStatus.Completed)
            {
                transfer.CompletedAt = DateTime.UtcNow;
            }

            transfer.UpdatedBy = userId;
            transfer.UpdatedAt = DateTime.UtcNow;

            RecordOperation(db, operationId, "Receive", transfer.Id, transfer.RowVersion, userId, payloadFingerprint: payloadFingerprint);
            AddAudit(db, AuditActionCode.ReceiveStockTransfer.ToString(), transfer.Id, beforeJson, Serialize(transfer), userId);
            await db.SaveChangesAsync(cancellationToken);
            return transfer.RowVersion;
        }
    }
}
