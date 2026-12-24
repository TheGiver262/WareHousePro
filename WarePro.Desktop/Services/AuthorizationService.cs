using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using QuanLyHangHoa.Data;
using QuanLyHangHoa.Models;

namespace QuanLyHangHoa.Services
{
    public enum PermissionAction
    {
        ManageUsers,
        PostStockIn,
        PostStockOut,
        PostStockAdjustment,
        CreatePurchaseInvoice,
        CreateSalesInvoice,
        CreateWarrantyClaim,
        ViewReports,
        ManageMasterData,
        ManageAuditLogs,
        ApproveStock,
        CreateStockTransfer,
        ApproveStockTransfer,
        DispatchStockTransfer,
        ReceiveStockTransfer,
        ManageTransferIncident
    }

    public class AuthorizationService
    {
        // bảng quyền là nguồn duy nhất ở tầng service; giao diện ẩn nút chỉ là hỗ trợ, không thay thế kiểm tra này
        private static readonly Dictionary<string, HashSet<PermissionAction>> RolePermissions = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Quản trị viên"] = AllPermissions(),

            ["Quản lý"] = AllPermissionsExcept(PermissionAction.ManageUsers),

            ["Nhân viên bảo hành"] = new()
            {
                PermissionAction.CreateWarrantyClaim,
                PermissionAction.ViewReports
            },
            ["Nhân viên bán hàng"] = new()
            {
                PermissionAction.CreateSalesInvoice,
                PermissionAction.ViewReports
            },
            ["Nhân viên kho"] = new()
            {
                PermissionAction.PostStockIn,
                PermissionAction.PostStockOut,
                PermissionAction.PostStockAdjustment,
                PermissionAction.CreateStockTransfer,
                PermissionAction.DispatchStockTransfer,
                PermissionAction.ReceiveStockTransfer,
                PermissionAction.ManageTransferIncident,
                PermissionAction.ViewReports
            }
        };

        private static HashSet<PermissionAction> ViewOnlyPermissions()
        {
            return new HashSet<PermissionAction>
            {
                PermissionAction.ViewReports
            };
        }

        // tài khoản null, inactive hoặc role lạ mặc định không có quyền
        public static bool CanPerform(AppUser? user, PermissionAction action)
        {
            if (user == null || !user.IsActive || user.MustChangePassword || string.IsNullOrWhiteSpace(user.RoleCode))
            {
                return false;
            }

            return RolePermissions.TryGetValue(user.RoleCode, out var permissions)
                && permissions.Contains(action);
        }


        // đọc actor mới bằng no-tracking ngay trong context nghiệp vụ để thay đổi role/status có hiệu lực tức thì
        public static AppUser RequireFreshActor(
            AppDbContext db,
            int actorId,
            PermissionAction action) =>
            RequireFreshActor(db, actorId, action, null);

        internal static AppUser RequireFreshActor(
            AppDbContext db, int actorId, PermissionAction action, Func<Exception>? deniedExceptionFactory)
        {
            ArgumentNullException.ThrowIfNull(db);
            var actor = db.AppUsers.AsNoTracking().SingleOrDefault(user => user.Id == actorId);
            if (!CanPerform(actor, action))
            {
                throw deniedExceptionFactory?.Invoke() ?? new InvalidOperationException("The current user is not authorized for this action.");
            }
            return actor!;
        }
        private static HashSet<PermissionAction> AllPermissions()
        {
            return new HashSet<PermissionAction>((PermissionAction[])Enum.GetValues(typeof(PermissionAction)));
        }

        // tạo tập mới rồi loại quyền, tránh sửa nhầm tập quyền dùng chung của role khác
        private static HashSet<PermissionAction> AllPermissionsExcept(params PermissionAction[] excluded)
        {
            var permissions = AllPermissions();
            foreach (var action in excluded)
            {
                permissions.Remove(action);
            }

            return permissions;
        }
    }
}
