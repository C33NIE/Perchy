using DesktopDisplayBoard.Server.Data;
using DesktopDisplayBoard.Server.Hubs;
using DesktopDisplayBoard.Server.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace DesktopDisplayBoard.Server.Controllers;

[ApiController, Route("api/tasks"), Authorize]
public class TasksController(AppDbContext db, IHubContext<BoardHub> hub) : ControllerBase
{
    // ── My board ──────────────────────────────────────────────────────────────

    // Returns the caller's own tasks (including Sent Receipts) plus any
    // Incoming/Accepted tasks assigned to them by others.
    [HttpGet]
    public async Task<IActionResult> GetMyBoard()
    {
        var userId = GetUserId();
        var tasks = await db.Tasks
            .Where(t => t.OwnerId == userId ||
                        (t.AssignedToId == userId && t.AssignmentState == AssignmentState.Incoming) ||
                        (t.AssignedFromId != null && t.OwnerId == userId))
            .OrderBy(t => t.SortOrder)
            .ToListAsync();
        return Ok(tasks);
    }

    // ── Peek another user's board (read-only, no private tasks) ─────────────

    [HttpGet("user/{userId}")]
    public async Task<IActionResult> GetUserBoard(string userId)
    {
        var tasks = await db.Tasks
            .Where(t => t.OwnerId == userId
                     && !t.IsPrivate
                     && t.AssignmentState != AssignmentState.Sent   // hide sent receipts from peeks
                     && t.AssignmentState != AssignmentState.Rejected)
            .OrderBy(t => t.SortOrder)
            .ToListAsync();
        return Ok(tasks);
    }

    // ── Create ───────────────────────────────────────────────────────────────

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateTaskRequest req)
    {
        var userId = GetUserId();
        var displayName = GetDisplayName();

        var maxSort = await db.Tasks
            .Where(t => t.OwnerId == userId)
            .Select(t => (int?)t.SortOrder)
            .MaxAsync() ?? -1;

        var task = new TaskRecord
        {
            OwnerId     = userId,
            OwnerName   = displayName,
            Title       = req.Title,
            DueDate     = req.DueDate,
            SortOrder   = maxSort + 1
        };

        db.Tasks.Add(task);
        await db.SaveChangesAsync();
        return Ok(task);
    }

    // ── Update (title, dueDate, isDone, isPrivate, sortOrder) ────────────────

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateTaskRequest req)
    {
        var userId = GetUserId();
        var task = await db.Tasks.FindAsync(id);

        if (task is null || task.OwnerId != userId) return NotFound();

        // Sent receipts are read-only — only sortOrder changes are allowed
        if (task.AssignmentState == AssignmentState.Sent)
        {
            task.SortOrder = req.SortOrder ?? task.SortOrder;
            task.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            return Ok(task);
        }

        task.Title     = req.Title     ?? task.Title;
        task.DueDate   = req.DueDate;   // null clears the date intentionally
        task.IsDone    = req.IsDone    ?? task.IsDone;
        task.IsPrivate = req.IsPrivate ?? task.IsPrivate;
        task.SortOrder = req.SortOrder ?? task.SortOrder;
        task.UpdatedAt = DateTime.UtcNow;

        await db.SaveChangesAsync();
        return Ok(task);
    }

    // ── Delete ────────────────────────────────────────────────────────────────

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var userId = GetUserId();
        var task = await db.Tasks.FindAsync(id);

        if (task is null || task.OwnerId != userId) return NotFound();
        db.Tasks.Remove(task);
        await db.SaveChangesAsync();
        return NoContent();
    }

    // ── Assign to a teammate ──────────────────────────────────────────────────

    [HttpPost("{id:guid}/assign")]
    public async Task<IActionResult> Assign(Guid id, [FromBody] AssignRequest req)
    {
        var userId      = GetUserId();
        var displayName = GetDisplayName();
        var task        = await db.Tasks.FindAsync(id);

        if (task is null || task.OwnerId != userId)           return NotFound();
        if (task.IsPrivate)                                    return BadRequest("Private tasks cannot be assigned.");
        if (task.AssignmentState != AssignmentState.None)     return BadRequest("Task is already assigned.");

        // Update sender's record → Sent Receipt
        task.AssignmentState = AssignmentState.Sent;
        task.AssignedToId    = req.RecipientId;
        task.AssignedToName  = req.RecipientName;
        task.UpdatedAt       = DateTime.UtcNow;

        // Create recipient's Incoming record
        var incoming = new TaskRecord
        {
            OwnerId          = req.RecipientId,
            OwnerName        = req.RecipientName,
            Title            = task.Title,
            DueDate          = task.DueDate,
            AssignmentState  = AssignmentState.Incoming,
            AssignedFromId   = userId,
            AssignedFromName = displayName,
            LinkedTaskId     = task.Id,
            SortOrder        = 0   // incoming tasks appear at the top
        };

        db.Tasks.Add(incoming);
        await db.SaveChangesAsync();

        // Push to recipient's SignalR group
        await hub.Clients.Group(req.RecipientId)
            .SendAsync("TaskCreated", incoming);

        return Ok(task);
    }

    // ── Accept an incoming task ───────────────────────────────────────────────

    [HttpPost("{id:guid}/accept")]
    public async Task<IActionResult> Accept(Guid id)
    {
        var userId = GetUserId();
        var task   = await db.Tasks.FindAsync(id);

        if (task is null || task.OwnerId != userId)                  return NotFound();
        if (task.AssignmentState != AssignmentState.Incoming)        return BadRequest("Task is not in an Incoming state.");

        task.AssignmentState = AssignmentState.Accepted;
        task.UpdatedAt       = DateTime.UtcNow;

        // Propagate back to sender's Sent Receipt
        if (task.LinkedTaskId.HasValue)
        {
            var senderTask = await db.Tasks.FindAsync(task.LinkedTaskId.Value);
            if (senderTask is not null)
            {
                senderTask.AssignmentState = AssignmentState.Accepted;
                senderTask.UpdatedAt       = DateTime.UtcNow;

                await hub.Clients.Group(senderTask.OwnerId)
                    .SendAsync("TaskUpdated", senderTask);
            }
        }

        await db.SaveChangesAsync();
        return Ok(task);
    }

    // ── Reject an incoming task ───────────────────────────────────────────────

    [HttpPost("{id:guid}/reject")]
    public async Task<IActionResult> Reject(Guid id)
    {
        var userId = GetUserId();
        var task   = await db.Tasks.FindAsync(id);

        if (task is null || task.OwnerId != userId)           return NotFound();
        if (task.AssignmentState != AssignmentState.Incoming) return BadRequest("Task is not in an Incoming state.");

        // Propagate rejection back to sender before deleting recipient's record
        if (task.LinkedTaskId.HasValue)
        {
            var senderTask = await db.Tasks.FindAsync(task.LinkedTaskId.Value);
            if (senderTask is not null)
            {
                senderTask.AssignmentState = AssignmentState.Rejected;
                senderTask.UpdatedAt       = DateTime.UtcNow;

                await hub.Clients.Group(senderTask.OwnerId)
                    .SendAsync("TaskUpdated", senderTask);
            }
        }

        db.Tasks.Remove(task);
        await db.SaveChangesAsync();
        return NoContent();
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private string GetUserId() =>
        User.FindFirstValue("oid")
        ?? User.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? throw new UnauthorizedAccessException();

    private string GetDisplayName() =>
        User.FindFirstValue("name")
        ?? User.FindFirstValue(ClaimTypes.Name)
        ?? "Unknown";
}

public record CreateTaskRequest(string Title, DateTime? DueDate);
public record UpdateTaskRequest(string? Title, DateTime? DueDate, bool? IsDone, bool? IsPrivate, int? SortOrder);
public record AssignRequest(string RecipientId, string RecipientName);
