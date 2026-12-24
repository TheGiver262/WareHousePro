using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using QuanLyHangHoa.Models;

namespace QuanLyHangHoa.Services;

public interface IUserWarehouseScopeService
{
    Task<IReadOnlyList<int>> GetAuthorizedWarehouseIdsAsync(int userId, CancellationToken ct = default);
    Task<IReadOnlyList<int>> GetAssignedWarehouseIdsAsync(int userId, CancellationToken ct = default);
    Task<bool> HasAccessToWarehouseAsync(int userId, int warehouseId, CancellationToken ct = default);
    Task EnsureWarehouseAccessAsync(int userId, int warehouseId, CancellationToken ct = default);
    Task<IReadOnlyList<Warehouse>> GetAccessiblePhysicalWarehousesAsync(int userId, CancellationToken ct = default);
    Task<IReadOnlyList<Warehouse>> GetAssignablePhysicalWarehousesAsync(CancellationToken ct = default);
    Task<byte[]> GetUserRowVersionAsync(int userId, CancellationToken ct = default);
    Task<(IReadOnlyList<Warehouse> Warehouses, IReadOnlyList<int> AssignedWarehouseIds, byte[] RowVersion)> GetAssignmentSnapshotAsync(int targetUserId, CancellationToken ct = default);
    Task AssignUserToWarehousesAsync(int actorUserId, int targetUserId, IEnumerable<int> warehouseIds, byte[] expectedTargetUserRowVersion, Guid? operationId = null, CancellationToken ct = default);
}