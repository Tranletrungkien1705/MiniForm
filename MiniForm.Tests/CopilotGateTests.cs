using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using MiniForm.Services;
using Xunit;

namespace MiniForm.Tests;

public class CopilotGateTests
{
    [Theory]
    [InlineData("tenant", "chua-gan", "/api/v1/copilot/chat", true)]
    [InlineData("tenant", "CHUA-GAN", "/api/v1/copilot/confirm/x", true)]
    [InlineData("tenant", "CHUA-GAN", "/api/v1/copilot/cancel/x", true)]
    [InlineData("sub", "00000000-0000-0000-0000-000000000000", "/api/v1/copilot/chat", true)]
    [InlineData("tenant", "CHUA-GAN", "/api/v1/copilot/meta", false)]
    [InlineData("tenant", "VINACORE", "/api/v1/copilot/chat", false)]
    public async Task Assistant_IsClosed_ToUnassignedAccounts_EvenWithAnAdminRole(string type, string value, string path, bool blocked)
    {
        var ctx = new DefaultHttpContext { User = new(new ClaimsIdentity([new("role", "Admin"), new(type, value)], "x")) };
        ctx.Request.Path = path;
        var reached = false;
        await CopilotGate.InvokeAsync(ctx, _ => { reached = true; return Task.CompletedTask; });
        Assert.Equal(blocked, !reached);
        Assert.Equal(blocked ? 403 : 200, ctx.Response.StatusCode);
    }
}
