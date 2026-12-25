using System.Security.Claims;

namespace MiniForm.Services;

/// <summary>Trợ lý trả dữ liệu theo vai của phiên, nên tài khoản chưa gán tổ chức và token máy của MiniSSO không được hỏi, xác nhận hay hủy.</summary>
public static class CopilotGate
{
    private static readonly string[] Paths = ["/api/v1/copilot/chat", "/api/v1/copilot/confirm", "/api/v1/copilot/cancel"];

    public static async Task InvokeAsync(HttpContext ctx, RequestDelegate next)
    {
        if (Paths.Any(p => ctx.Request.Path.StartsWithSegments(p)) && ctx.User.Claims.Any(c =>
            (c.Type == "tenant" && c.Value.Equals("CHUA-GAN", StringComparison.OrdinalIgnoreCase)) || (c.Type == "sub" && c.Value == Guid.Empty.ToString())))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            await ctx.Response.WriteAsJsonAsync(new { error = "Tài khoản chưa được gán tổ chức, nhờ quản trị cấp quyền." });
            return;
        }
        await next(ctx);
    }
}
