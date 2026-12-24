using System.Linq;

namespace QuanLyHangHoa.Inventory;

/// <summary>
/// ghi chênh lệch kiểm kê như phát sinh In hoặc Out để giữ dấu vết thay vì sửa số tồn trực tiếp.
/// </summary>
public sealed class InventoryAdjustmentService
{
    private readonly IInventoryUnitOfWork _unitOfWork;
    private readonly IDefaultWarehouseProvider _warehouseProvider;
    private readonly IClock _clock;

    public InventoryAdjustmentService(
        IInventoryUnitOfWork unitOfWork,
        IDefaultWarehouseProvider warehouseProvider,
        IClock clock)
    {
        _unitOfWork = unitOfWork;
        _warehouseProvider = warehouseProvider;
        _clock = clock;
    }

    public void PostAdjustment(PostStockAdjustmentCommand command)
    {
        if (command.Status != StockDocumentStatus.Approved)
        {
            throw new InventoryDomainException("Only approved stock adjustments can be posted.");
        }

        if (!_unitOfWork.CanApproveStock(command.PostedByUserId))
        {
            throw new InventoryDomainException("You are not authorized to approve stock documents.");
        }

        if (string.IsNullOrWhiteSpace(command.Reason))
        {
            throw new InventoryDomainException("Stock adjustment reason is required.");
        }

        if (command.Lines.Count == 0)
        {
            throw new InventoryDomainException("Stock adjustment must contain at least one line.");
        }

        // mọi line dùng cùng kho mặc định và chỉ commit sau khi toàn bộ line đã qua validation.
        var warehouseId = _warehouseProvider.GetDefaultWarehouseId();
        foreach (var line in command.Lines)
            InventoryQuantityPrecision.RequireExact(line.Quantity);
        foreach (var line in command.Lines)
        {
            if (line.Quantity <= 0)
            {
                throw new InventoryDomainException("Stock adjustment quantity must be greater than zero.");
            }

            // serial được chuẩn hóa và kiểm tra theo hướng điều chỉnh trước khi tạo snapshot balance mới.
            var product = _unitOfWork.GetProduct(line.ProductId);
            var serialNumbers = line.SerialNumbers
                .Select(s => s.Trim())
                .Where(s => s.Length > 0)
                .ToArray();

            EnsureNoDuplicateSerials(serialNumbers);

            if (product.IsSerialTracked && serialNumbers.Length != line.Quantity)
            {
                throw new InventoryDomainException("Serial count must match stock adjustment quantity.");
            }

            if (!product.IsSerialTracked && serialNumbers.Length > 0)
            {
                throw new InventoryDomainException("Non-serial products cannot be adjusted with serial numbers.");
            }

            // nhiều dòng cùng sản phẩm lấy entity đã stage, nên dòng sau tính tiếp trên số mới của dòng trước.
            var balance = _unitOfWork.GetOrCreateBalance(line.ProductId, warehouseId);
            if (line.Direction == StockLedgerDirection.Out && balance.AvailableQuantity < line.Quantity)
            {
                throw new InventoryDomainException("Insufficient available stock.");
            }

            if (line.Direction == StockLedgerDirection.In)
            {
                foreach (var serialNumber in serialNumbers)
                {
                    if (_unitOfWork.SerialExists(serialNumber))
                    {
                        throw new InventoryDomainException($"Serial {serialNumber} already exists.");
                    }
                }
            }
            else
            {
                foreach (var serialNumber in serialNumbers)
                {
                    var serial = _unitOfWork.GetSerial(serialNumber);
                    if (serial.ProductId != line.ProductId)
                    {
                        throw new InventoryDomainException($"Serial {serialNumber} does not belong to product {line.ProductId}.");
                    }

                    if (serial.CurrentWarehouseId != warehouseId)
                    {
                        throw new InventoryDomainException($"Serial {serialNumber} is not in the default warehouse.");
                    }

                    if (serial.Status != SerialStatus.InStock)
                    {
                        throw new InventoryDomainException($"Serial {serialNumber} is not available.");
                    }
                }
            }

            // delta dương cho nhập bù, âm cho xuất giảm; ledger vẫn lưu quantity dương kèm Direction.
            // adjustment chỉ đổi on-hand và available; reserved thuộc luồng giữ chỗ nên được giữ nguyên.
            var signedQuantity = line.Direction == StockLedgerDirection.In ? line.Quantity : -line.Quantity;
            _unitOfWork.SaveBalance(balance with
            {
                OnHandQuantity = balance.OnHandQuantity + signedQuantity,
                AvailableQuantity = balance.AvailableQuantity + signedQuantity
            });

            foreach (var serialNumber in serialNumbers)
            {
                if (line.Direction == StockLedgerDirection.In)
                {
                    _unitOfWork.SaveSerial(new ProductSerialSnapshot(
                        serialNumber,
                        line.ProductId,
                        warehouseId,
                        SerialStatus.InStock));
                }
                else
                {
                    var serial = _unitOfWork.GetSerial(serialNumber);
                    _unitOfWork.SaveSerial(serial with
                    {
                        CurrentWarehouseId = null,
                        Status = SerialStatus.Inactive
                    });
                }
            }

            _unitOfWork.AddLedger(new StockLedgerEntry(
                command.DocumentId,
                "StockAdjustment",
                line.ProductId,
                warehouseId,
                line.Direction,
                line.Quantity,
                _clock.Now,
                command.PostedByUserId));
        }

        // một audit ở cấp chứng từ bao phủ toàn bộ ledger line và trạng thái Posted trong cùng commit.
        _unitOfWork.AddAudit(new AuditLogEntry(
            command.DocumentId,
            AuditActionCode.PostStockAdjustment,
            _clock.Now,
            command.PostedByUserId));

        _unitOfWork.MarkDocumentPosted(command.DocumentId, "StockAdjustment");
        // một commit là hàng rào nguyên tử; lỗi ở dòng cuối không để các dòng trước được ghi riêng.
        _unitOfWork.Commit();
    }

    private static void EnsureNoDuplicateSerials(string[] serialNumbers)
    {
        if (serialNumbers.Length != serialNumbers.Distinct(System.StringComparer.OrdinalIgnoreCase).Count())
        {
            throw new InventoryDomainException("Duplicate serials are not allowed.");
        }
    }
}
