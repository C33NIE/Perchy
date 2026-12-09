using DesktopDisplayBoard.Server.Data;
using DesktopDisplayBoard.Server.Hubs;
using DesktopDisplayBoard.Server.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace DesktopDisplayBoard.Server.Controllers;

[ApiController, Route("api/users"), Authorize]
public class UsersController(AppDbContext db, IHubContext<BoardHub> hub) : ControllerBase
{
    // Returns all org members who have ever sent a heartbeat, with live IsOnline status.
    // The client uses this to populate the Org Sidebar.
    [HttpGet]
    public async Task<IActionResult> GetOrgMembers()
    {
        var members = await db.Presences
            .OrderBy(p => p.DisplayName)
            .Select(p => new
            {
                p.UserId,
                p.DisplayName,
                IsOnline = p.LastHeartbeat > DateTime.UtcNow.AddMinutes(-5)
            })
            .ToListAsync();

        return Ok(members);
    }

    // Client calls this on startup and every 2 minutes.
    // Also registers the user in the presence table if first time.
    [HttpPost("heartbeat")]
    public async Task<IActionResult> Heartbeat()
    {
        var userId      = GetUserId();
        var displayName = GetDisplayName();

        var presence = await db.Presences.FindAsync(userId);
        if (presence is null)
        {
            presence = new UserPresence { UserId = userId, DisplayName = displayName };
            db.Presences.Add(presence);
        }
        else
        {
            presence.DisplayName  = displayName;
            presence.LastHeartbeat = DateTime.UtcNow;
        }

        await db.SaveChangesAsync();

        // Broadcast so all open widgets update the sidebar dot immediately
        await hub.Clients.All.SendAsync("PresenceChanged", userId, displayName, true);

        return Ok(new { userId, displayName, isOnline = true });
    }

    private string GetUserId() =>
        User.FindFirstValue("oid")
        ?? User.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? throw new UnauthorizedAccessException();

    private string GetDisplayName() =>
        User.FindFirstValue("name")
        ?? User.FindFirstValue(ClaimTypes.Name)
        ?? "Unknown";
}
