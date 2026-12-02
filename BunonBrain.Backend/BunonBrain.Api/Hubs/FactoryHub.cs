using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace BunonBrain.Api.Hubs;

/// <summary>
/// SignalR hub for server-to-client live updates. Mapped at
/// <c>/hubs/factory</c>. Auth is enforced by the permission attribute:
/// an anonymous negotiate returns 401 and a user without monitoring.view,
/// production.view or devices.view gets 403, so a WebSocket can never be
/// established without a valid, permitted access token. Clients never
/// call hub methods; this class is intentionally empty.
/// </summary>
[BunonBrain.Api.Authorization.RequirePermission(
    BunonBrain.Application.Access.Permissions.MonitoringView,
    BunonBrain.Application.Access.Permissions.ProductionView,
    BunonBrain.Application.Access.Permissions.DevicesView)]
public sealed class FactoryHub : Hub
{
    public const string PlatformGroup = "fh:platform";
    public static string FactoryGroup(Guid factoryId) => $"fh:f:{factoryId:N}";

    /// <summary>
    /// Each connection joins the groups of the caller's factories (a platform
    /// administrator: the platform group), so factory-specific broadcasts such
    /// as floor alerts reach only the people of that factory.
    /// </summary>
    public override async Task OnConnectedAsync()
    {
        var caller = BunonBrain.Application.Access.AccessContext.FromPrincipal(Context.User);
        if (caller is not null)
        {
            if (caller.IsPlatform) await Groups.AddToGroupAsync(Context.ConnectionId, PlatformGroup);
            foreach (var f in caller.FactoryIds) await Groups.AddToGroupAsync(Context.ConnectionId, FactoryGroup(f));
        }
        await base.OnConnectedAsync();
    }
}
