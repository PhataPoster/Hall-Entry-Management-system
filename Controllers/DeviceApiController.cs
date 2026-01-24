using HallEntryManagement.Data;
using HallEntryManagement.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HallEntryManagement.Controllers;

[ApiController]
[Route("api/device")]
public class DeviceApiController : ControllerBase
{
    private readonly ApplicationDbContext _context;
    private readonly IConfiguration _configuration;

    public DeviceApiController(ApplicationDbContext context, IConfiguration configuration)
    {
        _context = context;
        _configuration = configuration;
    }

    public sealed record VerifyRequest(
        string DeviceId,
        int FingerId,
        int? Confidence,
        string? GateName,
        string? Direction
    );

    public sealed record VerifyResponse(
        bool Allow,
        string Message,
        string? UserType,
        string? UserId,
        string? UserName,
        string? HallName
    );

    public sealed record NextCommandResponse(
        bool HasCommand,
        int? CommandId,
        string? Command,
        int? Seconds,
        int? FingerId,
        string? Message
    );

    public sealed record LastCaptureResponse(
        bool HasCapture,
        int? FingerId,
        int? Confidence,
        bool? Allow,
        DateTime? Time,
        string? Message
    );

    public sealed record AckCommandRequest(
        string DeviceId,
        int CommandId,
        string? Result,
        string? Details
    );

    [HttpGet("ping")]
    public IActionResult Ping() => Ok(new { ok = true, time = DateTime.UtcNow });

    // Device polls for manual commands created by the web UI.
    // Uses GateControlLogs as a lightweight command queue (no new DB table required).
    // Remarks format: dev=<deviceId>;cmd=<unlock|lock|auto_off>;sec=<n>;st=<p|s|d|f>
    [HttpGet("command/next")]
    public async Task<IActionResult> NextCommand([FromQuery] string deviceId)
    {
        if (!IsAuthorized())
            return Unauthorized(new { success = false, message = "Missing/invalid device API key" });

        if (string.IsNullOrWhiteSpace(deviceId))
            return BadRequest(new { success = false, message = "deviceId is required" });

        deviceId = deviceId.Trim();

        // Find oldest pending command for this device
        var pending = await _context.GateControlLogs
            .OrderBy(g => g.Time)
            .FirstOrDefaultAsync(g => g.Remarks != null
                && g.Remarks.Contains($"dev={deviceId}")
                && g.Remarks.Contains("st=p")
                && g.Remarks.Contains("cmd="));

        if (pending is null)
            return Ok(new NextCommandResponse(false, null, null, null, null, "No pending commands"));

        var meta = ParseMeta(pending.Remarks ?? string.Empty);
        meta.TryGetValue("cmd", out var cmd);
        meta.TryGetValue("sec", out var secRaw);
        meta.TryGetValue("fid", out var fidRaw);
        if (string.IsNullOrWhiteSpace(fidRaw))
            meta.TryGetValue("fingerId", out fidRaw);

        int? seconds = null;
        if (int.TryParse(secRaw, out var sec))
            seconds = sec;

        int? fingerId = null;
        if (int.TryParse(fidRaw, out var fid))
            fingerId = fid;

        // Mark as sent
        meta["st"] = "s";
        meta["sentAt"] = DateTime.UtcNow.ToString("o");
        pending.Remarks = BuildMeta(meta);
        _context.GateControlLogs.Update(pending);
        await _context.SaveChangesAsync();

        return Ok(new NextCommandResponse(true, pending.Id, cmd, seconds, fingerId, "Command ready"));
    }

    // Returns the most recent auto verify result for a device, parsed from GateControlLogs remarks.
    // Useful for browser UI to capture the sensor's slot ID without storing templates in DB.
    [HttpGet("last-capture")]
    public async Task<IActionResult> LastCapture([FromQuery] string deviceId)
    {
        if (!IsAuthorized())
            return Unauthorized(new { success = false, message = "Missing/invalid device API key" });

        if (string.IsNullOrWhiteSpace(deviceId))
            return BadRequest(new { success = false, message = "deviceId is required" });

        deviceId = deviceId.Trim();

        var last = await _context.GateControlLogs
            .OrderByDescending(g => g.Time)
            .FirstOrDefaultAsync(g => g.Remarks != null && g.Remarks.Contains($"device={deviceId}") && g.Remarks.Contains("fingerId="));

        if (last is null)
            return Ok(new LastCaptureResponse(false, null, null, null, null, "No capture yet"));

        var meta = ParseMeta(last.Remarks ?? string.Empty);
        int? fingerId = null;
        int? confidence = null;
        if (meta.TryGetValue("fingerId", out var fidRaw) && int.TryParse(fidRaw, out var fid))
            fingerId = fid;
        if (meta.TryGetValue("conf", out var confRaw) && int.TryParse(confRaw, out var conf))
            confidence = conf;

        bool? allow = null;
        if (!string.IsNullOrWhiteSpace(last.Action))
        {
            if (last.Action.Contains("Unlock", StringComparison.OrdinalIgnoreCase)) allow = true;
            else if (last.Action.Contains("Deny", StringComparison.OrdinalIgnoreCase)) allow = false;
        }

        return Ok(new LastCaptureResponse(true, fingerId, confidence, allow, last.Time, null));
    }

    [HttpPost("command/ack")]
    public async Task<IActionResult> AckCommand([FromBody] AckCommandRequest request)
    {
        if (!IsAuthorized())
            return Unauthorized(new { success = false, message = "Missing/invalid device API key" });

        if (request is null || string.IsNullOrWhiteSpace(request.DeviceId) || request.CommandId <= 0)
            return BadRequest(new { success = false, message = "Invalid request" });

        var log = await _context.GateControlLogs.FirstOrDefaultAsync(g => g.Id == request.CommandId);
        if (log is null)
            return NotFound(new { success = false, message = "Command not found" });

        var meta = ParseMeta(log.Remarks ?? string.Empty);
        meta.TryGetValue("dev", out var dev);
        if (!string.Equals(dev, request.DeviceId.Trim(), StringComparison.Ordinal))
            return BadRequest(new { success = false, message = "Device mismatch" });

        var result = (request.Result ?? "done").Trim().ToLowerInvariant();
        meta["st"] = result == "fail" ? "f" : "d";
        meta["ackAt"] = DateTime.UtcNow.ToString("o");
        if (!string.IsNullOrWhiteSpace(request.Details))
            meta["note"] = request.Details.Trim();

        log.Remarks = BuildMeta(meta);
        _context.GateControlLogs.Update(log);
        await _context.SaveChangesAsync();

        return Ok(new { success = true });
    }

    [HttpPost("verify")]
    public async Task<IActionResult> Verify([FromBody] VerifyRequest request)
    {
        if (!IsAuthorized())
            return Unauthorized(new { success = false, message = "Missing/invalid device API key" });

        if (request is null || string.IsNullOrWhiteSpace(request.DeviceId) || request.FingerId <= 0)
            return BadRequest(new { success = false, message = "Invalid request" });

        var gateName = string.IsNullOrWhiteSpace(request.GateName) ? "Main Gate" : request.GateName.Trim();

        var requestedDirection = (request.Direction ?? "auto").Trim().ToLowerInvariant();
        if (requestedDirection != "entry" && requestedDirection != "exit" && requestedDirection != "auto")
            requestedDirection = "auto";

        var match = await FindUserByFingerIdAsync(request.FingerId);
        var allow = match is not null;

        var effectiveDirection = requestedDirection;
        if (effectiveDirection == "auto")
        {
            // If we can't identify the user, default to entry (still will be denied anyway).
            if (match is null)
            {
                effectiveDirection = "entry";
            }
            else
            {
                // If last successful event is an entry (more recent than last exit), next is exit; otherwise entry.
                var userId = match.UserId;
                var userType = match.UserType;

                var lastEntry = await _context.HallEntryLogs
                    .AsNoTracking()
                    .Where(l => l.UserId == userId && l.UserType == userType && l.Result == "Success")
                    .OrderByDescending(l => l.EntryTime)
                    .Select(l => (DateTime?)l.EntryTime)
                    .FirstOrDefaultAsync();

                var lastExit = await _context.HallExitLogs
                    .AsNoTracking()
                    .Where(l => l.UserId == userId && l.UserType == userType && l.Result == "Success")
                    .OrderByDescending(l => l.ExitTime)
                    .Select(l => (DateTime?)l.ExitTime)
                    .FirstOrDefaultAsync();

                effectiveDirection = (lastEntry.HasValue && (!lastExit.HasValue || lastEntry.Value > lastExit.Value))
                    ? "exit"
                    : "entry";
            }
        }

        // Log gate decision
        _context.GateControlLogs.Add(new GateControlLog
        {
            Time = DateTime.Now,
            UserName = allow ? match!.UserName : "Device",
            UserRole = allow ? match!.UserType : "Device",
            Action = allow ? "Auto Unlock" : "Auto Deny",
            Remarks = $"device={request.DeviceId}; fingerId={request.FingerId}; conf={request.Confidence?.ToString() ?? "n/a"}; dir={effectiveDirection}; gate={gateName}"
        });

        if (allow)
        {
            // Prevent duplicate logs if the same finger is read repeatedly within a few seconds.
            var now = DateTime.Now;
            var duplicateWindow = TimeSpan.FromSeconds(3);

            if (effectiveDirection == "exit")
            {
                var last = await _context.HallExitLogs
                    .AsNoTracking()
                    .Where(l => l.UserId == match!.UserId && l.UserType == match.UserType && l.Result == "Success")
                    .OrderByDescending(l => l.ExitTime)
                    .FirstOrDefaultAsync();

                if (last is null || (now - last.ExitTime) > duplicateWindow)
                {
                _context.HallExitLogs.Add(new HallExitLog
                {
                    UserId = match!.UserId,
                    UserName = match.UserName,
                    UserType = match.UserType,
                    HallName = match.HallName,
                    GateName = gateName,
                    ExitTime = now,
                    FingerprintScore = request.Confidence,
                    Result = "Success"
                });
                }
            }
            else
            {
                var last = await _context.HallEntryLogs
                    .AsNoTracking()
                    .Where(l => l.UserId == match!.UserId && l.UserType == match.UserType && l.Result == "Success")
                    .OrderByDescending(l => l.EntryTime)
                    .FirstOrDefaultAsync();

                if (last is null || (now - last.EntryTime) > duplicateWindow)
                {
                _context.HallEntryLogs.Add(new HallEntryLog
                {
                    UserId = match!.UserId,
                    UserName = match.UserName,
                    UserType = match.UserType,
                    HallName = match.HallName,
                    GateName = gateName,
                    EntryTime = now,
                    FingerprintScore = request.Confidence,
                    Result = "Success"
                });
                }
            }
        }

        await _context.SaveChangesAsync();

        var response = new VerifyResponse(
            Allow: allow,
            Message: allow ? "Allowed" : "Denied",
            UserType: match?.UserType,
            UserId: match?.UserId,
            UserName: match?.UserName,
            HallName: match?.HallName
        );

        return Ok(response);
    }

    private bool IsAuthorized()
    {
        var configuredKey = _configuration["DeviceApi:ApiKey"];
        if (string.IsNullOrWhiteSpace(configuredKey))
            return false;

        var headerKey = Request.Headers["X-Api-Key"].FirstOrDefault();
        var queryKey = Request.Query["apiKey"].FirstOrDefault();

        var provided = !string.IsNullOrWhiteSpace(headerKey) ? headerKey : queryKey;
        return string.Equals(provided, configuredKey, StringComparison.Ordinal);
    }

    private sealed record UserMatch(string UserType, string UserId, string UserName, string HallName);

    private async Task<UserMatch?> FindUserByFingerIdAsync(int fingerId)
    {
        var raw = fingerId.ToString();
        var legacy1 = $"SENSOR_ID:{fingerId}";
        var legacy2 = $"SENSOR:{fingerId}";

        var student = await _context.Students
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.FingerprintTemplate == raw || s.FingerprintTemplate == legacy1 || s.FingerprintTemplate == legacy2);
        if (student is not null)
            return new UserMatch("Student", student.StudentId, student.Name, student.HallName);

        var staff = await _context.Staff
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.FingerprintTemplate == raw || s.FingerprintTemplate == legacy1 || s.FingerprintTemplate == legacy2);
        if (staff is not null)
            return new UserMatch("Staff", staff.StaffId, staff.Name, staff.HallName);

        var provost = await _context.Provosts
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.FingerprintTemplate == raw || p.FingerprintTemplate == legacy1 || p.FingerprintTemplate == legacy2);
        if (provost is not null)
            return new UserMatch("Provost", provost.Email, provost.Name, provost.HallName);

        return null;
    }

    private static Dictionary<string, string> ParseMeta(string remarks)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(remarks))
            return dict;

        var parts = remarks.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var part in parts)
        {
            var idx = part.IndexOf('=');
            if (idx <= 0 || idx >= part.Length - 1)
                continue;
            var key = part.Substring(0, idx).Trim();
            var value = part.Substring(idx + 1).Trim();
            if (key.Length == 0) continue;
            dict[key] = value;
        }

        return dict;
    }

    private static string BuildMeta(Dictionary<string, string> meta)
    {
        // Keep short because GateControlLog.Remarks has MaxLength(255)
        // Preferred keys: dev, cmd, sec, st
        var order = new[] { "dev", "cmd", "sec", "st", "sentAt", "ackAt", "note" };
        var items = new List<string>(meta.Count);

        foreach (var key in order)
        {
            if (meta.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val))
                items.Add($"{key}={val}");
        }

        foreach (var kv in meta)
        {
            if (order.Contains(kv.Key, StringComparer.OrdinalIgnoreCase))
                continue;
            if (string.IsNullOrWhiteSpace(kv.Value))
                continue;
            items.Add($"{kv.Key}={kv.Value}");
        }

        var s = string.Join(";", items);
        return s.Length <= 255 ? s : s.Substring(0, 255);
    }
}
