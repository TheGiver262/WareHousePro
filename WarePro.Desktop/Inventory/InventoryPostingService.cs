using System.Linq;
using System;
using System.Collections.Generic;

namespace QuanLyHangHoa.Inventory;

/// <summary>
/// kiểm tra quyền và invariant tồn kho trước khi ghi balance, serial, ledger, audit và trạng thái trong một commit.
/// </summary>
public sealed class InventoryPostingService
{
    private readonly IInventoryUnitOfWork _unitOfWork;
    private readonly IDefaultWarehouseProvider _warehouseProvider;
    private readonly IClock _clock;

    public InventoryPostingService(
        IInventoryUnitOfWork unitOfWork,
        IDefaultWarehouseProvider warehouseProvider,
        IClock clock)
    {
        _unitOfWork = unitOfWork;
        _warehouseProvider = warehouseProvider;
        _clock = clock;
    }

    // số lượng của command đã ở đơn vị tồn kho; serial được chuẩn hóa trước mọi thay đổi dữ liệu.
    public void PostStockIn(PostStockInCommand command)
    {
        EnsureApprovedAndAuthorized(command.Status, command.PostedByUserId, "stock-in",
            allowWarrantyPermission: command.Kind == StockInKind.WarrantyReceive);

        InventoryQuantityPrecision.RequireExact(command.Quantity);
        if (command.Quantity <= 0)
        {
            throw new InventoryDomainException("Stock-in quantity must be greater than zero.");
        }

        var warehouseId = command.WarehouseId;
        var product = _unitOfWork.GetProduct(command.ProductId);
        var serialNumbers = QuanLyHangHoa.Helpers.SerialNumberNormalizer.NormalizeAll(command.SerialNumbers).ToArray();

        EnsureNoDuplicateSerials(serialNumbers);

        if (product.IsSerialTracked && serialNumbers.Length != command.Quantity)
        {
            throw new InventoryDomainException("Serial count must match stock-in quantity.");
        }

        if (!product.IsSerialTracked && serialNumbers.Length > 0)
        {
            throw new InventoryDomainException("Non-serial products cannot receive serial numbers.");
        }

        foreach (var serialNumber in serialNumbers)
        {
            if (_unitOfWork.SerialExists(serialNumber))
            {
                throw new InventoryDomainException($"Serial {serialNumber} already exists.");
            }
        }

        // entity balance vẫn được EF track với rowversion gốc để phát hiện client khác vừa đổi tồn.
        // balance là số hiện tại; ledger phía dưới giữ lịch sử phát sinh dẫn tới số mới.
        var balance = _unitOfWork.GetOrCreateBalance(command.ProductId, warehouseId);
        _unitOfWork.SaveBalance(balance with
        {
            OnHandQuantity = balance.OnHandQuantity + command.Quantity,
            AvailableQuantity = balance.AvailableQuantity + command.Quantity
        });

        // ProductSerial là nguồn chuẩn vị trí từng thiết bị; balance chỉ giữ tổng lượng theo kho.
        foreach (var serialNumber in serialNumbers)
        {
            _unitOfWork.SaveSerial(new ProductSerialSnapshot(
                serialNumber,
                command.ProductId,
                warehouseId,
                SerialStatus.InStock,
                StockInLineId: command.StockInLineId));
        }

        _unitOfWork.AddLedger(new StockLedgerEntry(
            command.DocumentId,
            "StockIn",
            command.ProductId,
            warehouseId,
            StockLedgerDirection.In,
            command.Quantity,
            _clock.Now,
            command.PostedByUserId));

        _unitOfWork.AddAudit(new AuditLogEntry(
            command.DocumentId,
            AuditActionCode.PostStockIn,
            _clock.Now,
            command.PostedByUserId));

        // trạng thái Posted được lưu cùng balance, serial, ledger và audit để không có chứng từ nửa ghi sổ.
        _unitOfWork.MarkDocumentPosted(command.DocumentId, "StockIn");
        _unitOfWork.Commit();
    }

    // chỉ các loại xuất kho đã định nghĩa mới được dùng chung luồng trừ tồn và chuyển trạng thái serial.
    public void PostStockOut(PostStockOutCommand command)
    {
        EnsureApprovedAndAuthorized(command.Status, command.PostedByUserId, "stock-out",
            allowWarrantyPermission: command.Kind == StockOutKind.WarrantyReplacement);
        if (command.Kind != StockOutKind.Sale &&
            command.Kind != StockOutKind.Adjustment &&
            command.Kind != StockOutKind.WarrantyReplacement)
        {
            throw new InventoryDomainException("Only sale, adjustment or warranty-replacement stock-out can be posted by this service.");
        }

        InventoryQuantityPrecision.RequireExact(command.Quantity);
        if (command.Quantity <= 0)
        {
            throw new InventoryDomainException("Stock-out quantity must be greater than zero.");
        }

        var warehouseId = command.WarehouseId;
        var product = _unitOfWork.GetProduct(command.ProductId);
        var serialNumbers = QuanLyHangHoa.Helpers.SerialNumberNormalizer.NormalizeAll(command.SerialNumbers).ToArray();

        EnsureNoDuplicateSerials(serialNumbers);

        if (product.IsSerialTracked && serialNumbers.Length != command.Quantity)
        {
            throw new InventoryDomainException("Serial count must match stock-out quantity.");
        }

        if (!product.IsSerialTracked && serialNumbers.Length > 0)
        {
            throw new InventoryDomainException("Non-serial products cannot be issued with serial numbers.");
        }

        // AvailableQuantity là cổng chống âm kho; OnHand và Available cùng giảm khi chưa có reservation riêng.
        var balance = _unitOfWork.FindBalance(command.ProductId, warehouseId);
        if (balance is null || balance.AvailableQuantity < command.Quantity)
        {
            throw new InventoryDomainException("Insufficient available stock.");
        }

        // kiểm hết serial trước khi stage số tồn để một serial sai không tạo trạng thái dở dang trong unit of work.
        foreach (var serialNumber in serialNumbers)
        {
            var serial = _unitOfWork.GetSerial(serialNumber);
            if (serial.ProductId != command.ProductId)
            {
                throw new InventoryDomainException($"Serial {serialNumber} does not belong to product {command.ProductId}.");
            }

            if (serial.CurrentWarehouseId != warehouseId)
            {
                throw new InventoryDomainException($"Serial {serialNumber} is not in the specified warehouse.");
            }

            if (serial.Status != SerialStatus.InStock)
            {
                throw new InventoryDomainException($"Serial {serialNumber} is not available.");
            }
        }

        // dùng đúng snapshot vừa kiểm available để phép kiểm và phép trừ dựa trên cùng một phiên bản dữ liệu.
        _unitOfWork.SaveBalance(balance with
        {
            OnHandQuantity = balance.OnHandQuantity - command.Quantity,
            AvailableQuantity = balance.AvailableQuantity - command.Quantity
        });

        foreach (var serialNumber in serialNumbers)
        {
            var serial = _unitOfWork.GetSerial(serialNumber);
            _unitOfWork.SaveSerial(serial with
            {
                Status = command.Kind == StockOutKind.Adjustment ? SerialStatus.Inactive : SerialStatus.Sold,
                CurrentWarehouseId = null
            });
        }

        _unitOfWork.AddLedger(new StockLedgerEntry(
            command.DocumentId,
            "StockOut",
            command.ProductId,
            warehouseId,
            StockLedgerDirection.Out,
            command.Quantity,
            _clock.Now,
            command.PostedByUserId));

        _unitOfWork.AddAudit(new AuditLogEntry(
            command.DocumentId,
            AuditActionCode.PostStockOut,
            _clock.Now,
            command.PostedByUserId));

        _unitOfWork.MarkDocumentPosted(command.DocumentId, "StockOut");
        _unitOfWork.Commit();
    }


    public void ReserveStockTransfer(ReserveStockTransferCommand command)
    {
        foreach (var line in command.Lines)
            InventoryQuantityPrecision.RequireExact(line.Quantity);
        foreach (var line in command.Lines)
        {
            if (line.Quantity <= 0) continue;
            var product = _unitOfWork.GetProduct(line.ProductId);
            var serialNumbers = QuanLyHangHoa.Helpers.SerialNumberNormalizer.NormalizeAll(line.SerialNumbers).ToArray();
            EnsureNoDuplicateSerials(serialNumbers);

            if (product.IsSerialTracked)
            {
                if (line.Quantity != decimal.Truncate(line.Quantity))
                {
                    throw new InventoryDomainException($"Hàng hóa #{product.ProductId} quản lý theo serial yêu cầu số lượng nguyên.");
                }

                if (serialNumbers.Length != line.Quantity)
                {
                    throw new InventoryDomainException("Số lượng serial không khớp với số lượng đặt giữ.");
                }
            }
            else if (serialNumbers.Length > 0)
            {
                throw new InventoryDomainException("Hàng hóa không quản lý serial không được truyền danh sách serial.");
            }

            var balance = _unitOfWork.FindBalance(line.ProductId, command.WarehouseId);
            if (balance is null || balance.AvailableQuantity < line.Quantity)
            {
                throw new InventoryDomainException($"Không đủ tồn kho khả dụng để đặt giữ cho sản phẩm {line.ProductId}.");
            }

            foreach (var sn in serialNumbers)
            {
                var serial = _unitOfWork.GetSerial(sn);
                if (serial.ProductId != line.ProductId)
                    throw new InventoryDomainException($"Serial {sn} không thuộc sản phẩm {line.ProductId}.");
                if (serial.CurrentWarehouseId != command.WarehouseId)
                    throw new InventoryDomainException($"Serial {sn} không ở kho nguồn.");
                if (serial.Status != SerialStatus.InStock)
                    throw new InventoryDomainException($"Serial {sn} không ở trạng thái sẵn sàng để đặt giữ.");

                _unitOfWork.SaveSerial(serial with { Status = SerialStatus.Reserved });
            }

            _unitOfWork.SaveBalance(balance with
            {
                AvailableQuantity = balance.AvailableQuantity - line.Quantity,
                ReservedQuantity = balance.ReservedQuantity + line.Quantity
            });
        }

        _unitOfWork.AddAudit(new AuditLogEntry(command.DocumentId, AuditActionCode.ReserveStockTransfer, _clock.Now, command.PerformedByUserId));
        _unitOfWork.Commit();
    }

    public void ReleaseStockTransferReservation(ReleaseStockTransferReservationCommand command)
    {
        foreach (var line in command.Lines)
            InventoryQuantityPrecision.RequireExact(line.Quantity);
        foreach (var line in command.Lines)
        {
            if (line.Quantity <= 0) continue;
            var product = _unitOfWork.GetProduct(line.ProductId);
            var serialNumbers = QuanLyHangHoa.Helpers.SerialNumberNormalizer.NormalizeAll(line.SerialNumbers).ToArray();
            EnsureNoDuplicateSerials(serialNumbers);

            if (product.IsSerialTracked)
            {
                if (line.Quantity != decimal.Truncate(line.Quantity))
                {
                    throw new InventoryDomainException($"Hàng hóa #{product.ProductId} quản lý theo serial yêu cầu số lượng nguyên.");
                }

                if (serialNumbers.Length != line.Quantity)
                {
                    throw new InventoryDomainException($"Số lượng serial ({serialNumbers.Length}) không khớp với số lượng giải phóng ({line.Quantity}) cho sản phẩm {line.ProductId}.");
                }
            }
            else if (serialNumbers.Length > 0)
            {
                throw new InventoryDomainException("Hàng hóa không quản lý serial không được truyền danh sách serial.");
            }

            var balance = _unitOfWork.FindBalance(line.ProductId, command.WarehouseId);
            if (balance is null || balance.ReservedQuantity < line.Quantity)
            {
                throw new InventoryDomainException($"Số lượng đặt giữ không đủ để giải phóng cho sản phẩm {line.ProductId}. Yêu cầu {line.Quantity}, hiện có {balance?.ReservedQuantity ?? 0}.");
            }

            // P1: Xác thực toàn bộ serial TRƯỚC KHI sửa bất kỳ balance nào (Fail-Closed)
            var serialEntities = new List<ProductSerialSnapshot>();
            foreach (var sn in serialNumbers)
            {
                var serial = _unitOfWork.GetSerial(sn);
                if (serial.Status != SerialStatus.Reserved || serial.CurrentWarehouseId != command.WarehouseId)
                {
                    throw new InventoryDomainException($"Serial {sn} không ở trạng thái Reserved tại kho {command.WarehouseId}. Trạng thái hiện tại: {serial.Status}, Kho: {serial.CurrentWarehouseId}.");
                }
                serialEntities.Add(serial);
            }

            // Sau khi xác thực 100% hợp lệ: Cập nhật Serial sang InStock
            foreach (var serial in serialEntities)
            {
                _unitOfWork.SaveSerial(serial with { Status = SerialStatus.InStock });
            }

            // Trừ chính xác ReservedQuantity và cộng AvailableQuantity (Fail-closed)
            _unitOfWork.SaveBalance(balance with
            {
                ReservedQuantity = balance.ReservedQuantity - line.Quantity,
                AvailableQuantity = balance.AvailableQuantity + line.Quantity
            });
        }

        _unitOfWork.AddAudit(new AuditLogEntry(command.DocumentId, AuditActionCode.ReleaseStockTransferReservation, _clock.Now, command.PerformedByUserId));
        _unitOfWork.Commit();
    }

    public void PostStockTransferDispatch(PostStockTransferDispatchCommand command)
    {
        if (command.FromWarehouseId == command.InTransitWarehouseId)
        {
            throw new InventoryDomainException("Kho nguồn và kho trung chuyển không thể trùng nhau.");
        }

        foreach (var line in command.Lines)
            InventoryQuantityPrecision.RequireExact(line.Quantity);
        foreach (var line in command.Lines)
        {
            if (line.Quantity <= 0) throw new InventoryDomainException("Số lượng xuất chuyển kho phải lớn hơn 0.");
            var product = _unitOfWork.GetProduct(line.ProductId);
            var serialNumbers = QuanLyHangHoa.Helpers.SerialNumberNormalizer.NormalizeAll(line.SerialNumbers).ToArray();
            EnsureNoDuplicateSerials(serialNumbers);

            if (product.IsSerialTracked)
            {
                if (line.Quantity != decimal.Truncate(line.Quantity))
                {
                    throw new InventoryDomainException($"Hàng hóa #{product.ProductId} quản lý theo serial yêu cầu số lượng nguyên.");
                }

                if (serialNumbers.Length != line.Quantity)
                {
                    throw new InventoryDomainException("Số lượng serial không khớp với số lượng xuất chuyển.");
                }
            }
            else if (serialNumbers.Length > 0)
            {
                throw new InventoryDomainException("Hàng hóa không quản lý serial không được truyền danh sách serial.");
            }

            var fromBalance = _unitOfWork.FindBalance(line.ProductId, command.FromWarehouseId);
            if (fromBalance is null || fromBalance.OnHandQuantity < line.Quantity)
            {
                throw new InventoryDomainException($"Tồn kho nguồn không đủ để xuất chuyển sản phẩm {line.ProductId}.");
            }

            if (fromBalance.ReservedQuantity < line.Quantity)
            {
                throw new InventoryDomainException($"Số lượng đặt giữ không đủ để xuất chuyển sản phẩm {line.ProductId}. Yêu cầu {line.Quantity}, hiện có {fromBalance.ReservedQuantity}.");
            }

            _unitOfWork.SaveBalance(fromBalance with
            {
                OnHandQuantity = fromBalance.OnHandQuantity - line.Quantity,
                ReservedQuantity = fromBalance.ReservedQuantity - line.Quantity
            });

            // Tồn tại kho trung chuyển (InTransit): tăng OnHandQuantity nhưng giữ AvailableQuantity = 0!
            var inTransitBalance = _unitOfWork.GetOrCreateBalance(line.ProductId, command.InTransitWarehouseId);
            _unitOfWork.SaveBalance(inTransitBalance with
            {
                OnHandQuantity = inTransitBalance.OnHandQuantity + line.Quantity,
                AvailableQuantity = 0m
            });

            foreach (var sn in serialNumbers)
            {
                var serial = _unitOfWork.GetSerial(sn);
                if (serial.ProductId != line.ProductId)
                    throw new InventoryDomainException($"Serial {sn} không thuộc sản phẩm {line.ProductId}.");
                if (serial.CurrentWarehouseId != command.FromWarehouseId)
                    throw new InventoryDomainException($"Serial {sn} không ở kho nguồn.");
                if (serial.Status != SerialStatus.Reserved)
                    throw new InventoryDomainException($"Serial {sn} không ở trạng thái đã đặt giữ (Reserved) để xuất chuyển.");

                _unitOfWork.SaveSerial(serial with
                {
                    Status = SerialStatus.InTransit,
                    CurrentWarehouseId = command.InTransitWarehouseId,
                    StockTransferLineId = line.StockTransferLineId
                });
            }

            _unitOfWork.AddLedger(new StockLedgerEntry(
                command.DocumentId,
                "StockTransfer",
                line.ProductId,
                command.FromWarehouseId,
                StockLedgerDirection.Out,
                line.Quantity,
                _clock.Now,
                command.PostedByUserId));

            _unitOfWork.AddLedger(new StockLedgerEntry(
                command.DocumentId,
                "StockTransfer",
                line.ProductId,
                command.InTransitWarehouseId,
                StockLedgerDirection.In,
                line.Quantity,
                _clock.Now,
                command.PostedByUserId));
        }

        _unitOfWork.AddAudit(new AuditLogEntry(command.DocumentId, AuditActionCode.DispatchStockTransfer, _clock.Now, command.PostedByUserId));
        _unitOfWork.Commit();
    }

    public void PostStockTransferReceipt(PostStockTransferReceiptCommand command)
    {
        foreach (var line in command.Lines)
            InventoryQuantityPrecision.RequireExact(line.Quantity);
        foreach (var line in command.Lines)
        {
            if (line.Quantity <= 0) continue;
            var product = _unitOfWork.GetProduct(line.ProductId);
            var serialNumbers = QuanLyHangHoa.Helpers.SerialNumberNormalizer.NormalizeAll(line.SerialNumbers).ToArray();
            EnsureNoDuplicateSerials(serialNumbers);

            if (product.IsSerialTracked)
            {
                if (line.Quantity != decimal.Truncate(line.Quantity))
                {
                    throw new InventoryDomainException($"Hàng hóa #{product.ProductId} quản lý theo serial yêu cầu số lượng nguyên.");
                }

                if (serialNumbers.Length != line.Quantity)
                {
                    throw new InventoryDomainException("Số lượng serial không khớp với số lượng nhận hàng.");
                }
            }
            else if (serialNumbers.Length > 0)
            {
                throw new InventoryDomainException("Hàng hóa không quản lý serial không được truyền danh sách serial.");
            }

            var inTransitBalance = _unitOfWork.FindBalance(line.ProductId, command.InTransitWarehouseId);
            if (inTransitBalance is null || inTransitBalance.OnHandQuantity < line.Quantity)
            {
                throw new InventoryDomainException($"Tồn kho trung chuyển không đủ để nhận sản phẩm {line.ProductId}.");
            }

            _unitOfWork.SaveBalance(inTransitBalance with
            {
                OnHandQuantity = inTransitBalance.OnHandQuantity - line.Quantity,
                AvailableQuantity = 0m
            });

            var toBalance = _unitOfWork.GetOrCreateBalance(line.ProductId, command.ToWarehouseId);
            _unitOfWork.SaveBalance(toBalance with
            {
                OnHandQuantity = toBalance.OnHandQuantity + line.Quantity,
                AvailableQuantity = toBalance.AvailableQuantity + line.Quantity
            });

            foreach (var sn in serialNumbers)
            {
                var serial = _unitOfWork.GetSerial(sn);
                if (serial.ProductId != line.ProductId)
                    throw new InventoryDomainException($"Serial {sn} không thuộc sản phẩm {line.ProductId}.");
                if (serial.CurrentWarehouseId != command.InTransitWarehouseId)
                    throw new InventoryDomainException($"Serial {sn} không ở kho trung chuyển.");
                if (serial.Status != SerialStatus.InTransit)
                    throw new InventoryDomainException($"Serial {sn} không ở trạng thái đang vận chuyển (InTransit).");

                _unitOfWork.SaveSerial(serial with
                {
                    Status = SerialStatus.InStock,
                    CurrentWarehouseId = command.ToWarehouseId,
                    StockTransferLineId = null
                });
            }

            _unitOfWork.AddLedger(new StockLedgerEntry(
                command.DocumentId,
                "StockTransfer_Receipt",
                line.ProductId,
                command.InTransitWarehouseId,
                StockLedgerDirection.Out,
                line.Quantity,
                _clock.Now,
                command.PostedByUserId));

            _unitOfWork.AddLedger(new StockLedgerEntry(
                command.DocumentId,
                "StockTransfer_Receipt",
                line.ProductId,
                command.ToWarehouseId,
                StockLedgerDirection.In,
                line.Quantity,
                _clock.Now,
                command.PostedByUserId));
        }

        _unitOfWork.AddAudit(new AuditLogEntry(command.DocumentId, AuditActionCode.ReceiveStockTransfer, _clock.Now, command.PostedByUserId));
        _unitOfWork.Commit();
    }

    public void PostStockTransferIncident(PostStockTransferIncidentCommand command)
    {
        foreach (var line in command.Lines)
            InventoryQuantityPrecision.RequireExact(line.Quantity);
        foreach (var line in command.Lines)
        {
            if (line.Quantity <= 0) continue;
            var product = _unitOfWork.GetProduct(line.ProductId);
            var serialNumbers = QuanLyHangHoa.Helpers.SerialNumberNormalizer.NormalizeAll(line.SerialNumbers).ToArray();
            EnsureNoDuplicateSerials(serialNumbers);

            if (product.IsSerialTracked)
            {
                if (line.Quantity != decimal.Truncate(line.Quantity))
                {
                    throw new InventoryDomainException($"Hàng hóa #{product.ProductId} quản lý theo serial yêu cầu số lượng nguyên.");
                }

                if (serialNumbers.Length != line.Quantity)
                {
                    throw new InventoryDomainException("Số lượng serial không khớp với số lượng sự cố.");
                }
            }
            else if (serialNumbers.Length > 0)
            {
                throw new InventoryDomainException("Hàng hóa không quản lý serial không được truyền danh sách serial.");
            }

            var inTransitBalance = _unitOfWork.FindBalance(line.ProductId, command.InTransitWarehouseId);
            if (inTransitBalance is null || inTransitBalance.OnHandQuantity < line.Quantity)
            {
                throw new InventoryDomainException($"Tồn kho trung chuyển không đủ để xử lý sự cố cho sản phẩm {line.ProductId}.");
            }

            _unitOfWork.SaveBalance(inTransitBalance with
            {
                OnHandQuantity = inTransitBalance.OnHandQuantity - line.Quantity,
                AvailableQuantity = 0m
            });

            if (command.Type == TransferIncidentType.Lost)
            {
                foreach (var sn in serialNumbers)
                {
                    var serial = _unitOfWork.GetSerial(sn);
                    if (serial.ProductId != line.ProductId)
                        throw new InventoryDomainException($"Serial {sn} không thuộc sản phẩm {line.ProductId}.");
                    if (serial.CurrentWarehouseId != command.InTransitWarehouseId)
                        throw new InventoryDomainException($"Serial {sn} không ở kho trung chuyển.");
                    if (serial.Status != SerialStatus.InTransit)
                        throw new InventoryDomainException($"Serial {sn} không ở trạng thái đang vận chuyển (InTransit).");

                    _unitOfWork.SaveSerial(serial with
                    {
                        Status = SerialStatus.Lost,
                        CurrentWarehouseId = null,
                        StockTransferLineId = null
                    });
                }

                _unitOfWork.AddLedger(new StockLedgerEntry(
                    command.DocumentId,
                    "StockTransfer_Lost",
                    line.ProductId,
                    command.InTransitWarehouseId,
                    StockLedgerDirection.Out,
                    line.Quantity,
                    _clock.Now,
                    command.PostedByUserId));
            }
            else if (command.Type == TransferIncidentType.Damaged)
            {
                if (!command.DefectiveWarehouseId.HasValue)
                {
                    throw new InventoryDomainException("Cần chỉ định kho hàng lỗi khi xử lý sự cố hỏng hàng.");
                }

                var defBalance = _unitOfWork.GetOrCreateBalance(line.ProductId, command.DefectiveWarehouseId.Value);
                _unitOfWork.SaveBalance(defBalance with
                {
                    OnHandQuantity = defBalance.OnHandQuantity + line.Quantity,
                    AvailableQuantity = 0m // Khu hàng lỗi giữ Available = 0!
                });

                foreach (var sn in serialNumbers)
                {
                    var serial = _unitOfWork.GetSerial(sn);
                    if (serial.ProductId != line.ProductId)
                        throw new InventoryDomainException($"Serial {sn} không thuộc sản phẩm {line.ProductId}.");
                    if (serial.CurrentWarehouseId != command.InTransitWarehouseId)
                        throw new InventoryDomainException($"Serial {sn} không ở kho trung chuyển.");
                    if (serial.Status != SerialStatus.InTransit)
                        throw new InventoryDomainException($"Serial {sn} không ở trạng thái đang vận chuyển (InTransit).");

                    _unitOfWork.SaveSerial(serial with
                    {
                        Status = SerialStatus.Damaged,
                        CurrentWarehouseId = command.DefectiveWarehouseId.Value,
                        StockTransferLineId = null
                    });
                }

                _unitOfWork.AddLedger(new StockLedgerEntry(
                    command.DocumentId,
                    "StockTransfer_Damaged",
                    line.ProductId,
                    command.InTransitWarehouseId,
                    StockLedgerDirection.Out,
                    line.Quantity,
                    _clock.Now,
                    command.PostedByUserId));

                _unitOfWork.AddLedger(new StockLedgerEntry(
                    command.DocumentId,
                    "StockTransfer_Damaged",
                    line.ProductId,
                    command.DefectiveWarehouseId.Value,
                    StockLedgerDirection.In,
                    line.Quantity,
                    _clock.Now,
                    command.PostedByUserId));
            }
        }

        var action = command.Type == TransferIncidentType.Lost
            ? AuditActionCode.ResolveStockTransferLost
            : AuditActionCode.ResolveStockTransferDamaged;
        _unitOfWork.AddAudit(new AuditLogEntry(command.DocumentId, action, _clock.Now, command.PostedByUserId));
        _unitOfWork.Commit();
    }

    public void PostStockTransferReturn(PostStockTransferReturnCommand command)
    {
        foreach (var line in command.Lines)
            InventoryQuantityPrecision.RequireExact(line.Quantity);
        foreach (var line in command.Lines)
        {
            if (line.Quantity <= 0) continue;
            var product = _unitOfWork.GetProduct(line.ProductId);
            var serialNumbers = QuanLyHangHoa.Helpers.SerialNumberNormalizer.NormalizeAll(line.SerialNumbers).ToArray();
            EnsureNoDuplicateSerials(serialNumbers);

            if (product.IsSerialTracked)
            {
                if (line.Quantity != decimal.Truncate(line.Quantity))
                {
                    throw new InventoryDomainException($"Hàng hóa #{product.ProductId} quản lý theo serial yêu cầu số lượng nguyên.");
                }

                if (serialNumbers.Length != line.Quantity)
                {
                    throw new InventoryDomainException("Số lượng serial không khớp với số lượng hoàn hàng.");
                }
            }
            else if (serialNumbers.Length > 0)
            {
                throw new InventoryDomainException("Hàng hóa không quản lý serial không được truyền danh sách serial.");
            }

            var inTransitBalance = _unitOfWork.FindBalance(line.ProductId, command.InTransitWarehouseId);
            if (inTransitBalance is null || inTransitBalance.OnHandQuantity < line.Quantity)
            {
                throw new InventoryDomainException($"Tồn kho trung chuyển không đủ để nhận trả hàng sản phẩm {line.ProductId}.");
            }

            _unitOfWork.SaveBalance(inTransitBalance with
            {
                OnHandQuantity = inTransitBalance.OnHandQuantity - line.Quantity,
                AvailableQuantity = 0m
            });

            var sourceBalance = _unitOfWork.GetOrCreateBalance(line.ProductId, command.SourceWarehouseId);
            _unitOfWork.SaveBalance(sourceBalance with
            {
                OnHandQuantity = sourceBalance.OnHandQuantity + line.Quantity,
                AvailableQuantity = sourceBalance.AvailableQuantity + line.Quantity
            });

            foreach (var sn in serialNumbers)
            {
                var serial = _unitOfWork.GetSerial(sn);
                if (serial.ProductId != line.ProductId)
                    throw new InventoryDomainException($"Serial {sn} không thuộc sản phẩm {line.ProductId}.");
                if (serial.CurrentWarehouseId != command.InTransitWarehouseId)
                    throw new InventoryDomainException($"Serial {sn} không ở kho trung chuyển.");
                if (serial.Status != SerialStatus.InTransit)
                    throw new InventoryDomainException($"Serial {sn} không ở trạng thái đang vận chuyển (InTransit).");

                _unitOfWork.SaveSerial(serial with
                {
                    Status = SerialStatus.InStock,
                    CurrentWarehouseId = command.SourceWarehouseId,
                    StockTransferLineId = null
                });
            }

            _unitOfWork.AddLedger(new StockLedgerEntry(
                command.DocumentId,
                "StockTransfer_Return",
                line.ProductId,
                command.InTransitWarehouseId,
                StockLedgerDirection.Out,
                line.Quantity,
                _clock.Now,
                command.PostedByUserId));

            _unitOfWork.AddLedger(new StockLedgerEntry(
                command.DocumentId,
                "StockTransfer_Return",
                line.ProductId,
                command.SourceWarehouseId,
                StockLedgerDirection.In,
                line.Quantity,
                _clock.Now,
                command.PostedByUserId));
        }

        _unitOfWork.AddAudit(new AuditLogEntry(command.DocumentId, AuditActionCode.ReturnStockTransfer, _clock.Now, command.PostedByUserId));
        _unitOfWork.Commit();
    }

    // lifecycle và permission đều phải đạt; quyền warranty chỉ mở cho đúng loại chứng từ bảo hành.
    private void EnsureApprovedAndAuthorized(
        StockDocumentStatus status,
        int userId,
        string documentType,
        bool allowWarrantyPermission)
    {
        if (status != StockDocumentStatus.Approved)
        {
            throw new InventoryDomainException($"Only approved {documentType} documents can be posted.");
        }

        var isAuthorized = allowWarrantyPermission
            ? _unitOfWork.CanProcessWarrantyStock(userId)
            : _unitOfWork.CanApproveStock(userId);
        if (!isAuthorized)
        {
            throw new InventoryDomainException("You are not authorized to approve stock documents.");
        }
    }

    // so sánh không phân biệt hoa thường vì serial khác casing vẫn là cùng một định danh vật lý.
    private static void EnsureNoDuplicateSerials(string[] serialNumbers)
    {
        if (serialNumbers.Length != serialNumbers.Distinct(System.StringComparer.OrdinalIgnoreCase).Count())
        {
            throw new InventoryDomainException("Duplicate serials are not allowed.");
        }
    }
}
