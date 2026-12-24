using System.Security.Claims;

namespace MiniForm.Services;

/// <summary>Phân biệt nhân viên nội bộ, quản trị viên và tài khoản bên ngoài theo vai trò trong phiên SSO.</summary>
public static class AccessRules
{
    // Liệt kê vai nội bộ được phép (danh mục vai của MiniSSO): vai lạ hoặc "service" là bên ngoài.
    private static readonly string[] Internal = ["admin", "superadmin", "systemtenantadmin", "networkadmin", "companyadmin", "manager", "director", "hr", "sales", "accountant", "warehouse", "dropshipmanager", "user"];
    private static readonly string[] Managers = ["admin", "superadmin", "systemtenantadmin", "manager", "director"];

    public static List<string> RolesOf(ClaimsPrincipal user) => user.Claims.Where(c => c.Type is "role" or "roles" or ClaimTypes.Role)
        .SelectMany(c => c.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToList();

    /// <summary>Tài khoản tự đăng ký ở MiniSSO chưa được quản trị gán tổ chức.</summary>
    private static bool IsUnassigned(ClaimsPrincipal user) => user.Claims.Any(c => c.Type == "tenant" && c.Value.Equals("CHUA-GAN", StringComparison.OrdinalIgnoreCase));
    public static bool IsExternal(ClaimsPrincipal user) => IsUnassigned(user) || (RolesOf(user) is { Count: > 0 } roles && !roles.Any(r => Internal.Contains(r.ToLowerInvariant())));
    public static bool IsAdmin(ClaimsPrincipal user) => RolesOf(user).Any(r => Managers[..3].Contains(r.ToLowerInvariant()));
    public static bool CanApproveAny(IEnumerable<string> roles) => roles.Any(r => Managers.Contains(r.ToLowerInvariant()));
}
