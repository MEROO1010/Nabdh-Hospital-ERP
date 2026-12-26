using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Nabdh.Api.Hubs;

/// <summary>
/// Real-time bed board. The API broadcasts "BedBoardChanged" after every
/// admission / transfer / discharge so open dashboards refresh instantly.
/// </summary>
[Authorize]
public sealed class BedBoardHub : Hub
{
}
