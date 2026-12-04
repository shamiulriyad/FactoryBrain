using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using Microsoft.AspNetCore.SignalR;

namespace BunonBrain.Api.Hubs;

/// <summary>
/// Live medical emergencies, mapped at <c>/hubs/medical</c>. Only the medical
/// emergency responders connect (medical.emergency.respond; administrators do
/// not hold it unless they also have a medical role). Each connection joins its
/// factories' groups, so an emergency reaches only that factory's medical team.
/// Server → client only: the "medicalEmergency" message carries a reference,
/// status, type and location, never clinical notes. If the socket is down the
/// stored notification (and the emergency page's polling) still reach them.
/// </summary>
[BunonBrain.Api.Authorization.RequirePermission(Permissions.MedicalEmergencyRespond)]
public sealed class MedicalHub : Hub
{
    public static string FactoryGroup(Guid factoryId) => $"mh:f:{factoryId:N}";

    public override async Task OnConnectedAsync()
    {
        var caller = AccessContext.FromPrincipal(Context.User);
        if (caller is not null)
            foreach (var f in caller.FactoryIds) await Groups.AddToGroupAsync(Context.ConnectionId, FactoryGroup(f));
        await base.OnConnectedAsync();
    }
}

/// <summary>SignalR <see cref="IMedicalPublisher"/>: failures are logged and dropped (the stored notification already went out).</summary>
public sealed class SignalRMedicalPublisher : IMedicalPublisher
{
    private readonly IHubContext<MedicalHub> _hub;
    private readonly ILogger<SignalRMedicalPublisher> _log;

    public SignalRMedicalPublisher(IHubContext<MedicalHub> hub, ILogger<SignalRMedicalPublisher> log) { _hub = hub; _log = log; }

    public async Task EmergencyAsync(MedEmergencyPing ping, CancellationToken ct)
    {
        try { await _hub.Clients.Group(MedicalHub.FactoryGroup(ping.FactoryId)).SendAsync("medicalEmergency", ping, ct); }
        catch (Exception ex) { _log.LogWarning(ex, "Medical emergency broadcast failed for {Reference}", ping.Reference); }
    }
}
