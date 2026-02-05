using HallEntryManagement.Data;
using HallEntryManagement.Models;
using Microsoft.AspNetCore.Hosting;  // <-- for IWebHostEnvironment
using Microsoft.AspNetCore.Http;     // <-- for IFormFile, Session
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using ClosedXML.Excel;
using MigraDocCore.DocumentObjectModel;
using MigraDocCore.DocumentObjectModel.Tables;
using MigraDocCore.Rendering;
namespace HallEntryManagement.Controllers
{
    public class AdminController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly IWebHostEnvironment _env;

        public sealed record StartDeviceEnrollRequest(string? DeviceId, string? CurrentTemplate);

        public AdminController(ApplicationDbContext context, IWebHostEnvironment env)
        {
            _context = context;
            _env = env;
        }

        // ===== Dashboard =====
        public IActionResult Dashboard()
        {
            if (!IsLoggedIn())
                return RedirectToAction("Login", "Account");

            // compute stats
            var today = DateTime.Today;
            var next = today.AddDays(1);

            var totalStudents = _context.Students.Count();
            var totalStaff = _context.Staff.Count();
            var totalProvosts = _context.Provosts.Count();

            var todaysEntries = _context.HallEntryLogs
                .Where(l => l.EntryTime >= today && l.EntryTime < next)
                .OrderBy(l => l.EntryTime)
                .ToList();

            var todaysExits = _context.HallExitLogs
                .Where(l => l.ExitTime >= today && l.ExitTime < next)
                .Count();

            var todaysFailed = todaysEntries.Count(l => l.Result == "Failed");
            var uniqueStudents = todaysEntries
                .Where(l => l.UserType == "Student")
                .Select(l => l.UserId)
                .Distinct()
                .Count();

            var lastLogs = _context.HallEntryLogs
                .OrderByDescending(l => l.EntryTime)
                .Take(10)
                .ToList();

            var lastExitLogs = _context.HallExitLogs
                .OrderByDescending(l => l.ExitTime)
                .Take(10)
                .ToList();

            // Gate status: default Locked; show Unlocked only briefly after an unlock event.
            var gateEvents = _context.GateControlLogs
                .OrderByDescending(g => g.Time)
                .Take(20)
                .ToList();

            var lastGate = gateEvents.FirstOrDefault();
            var lastUnlock = gateEvents.FirstOrDefault(x => x.Action.Contains("Unlock"));
            var lastLockOrDeny = gateEvents.FirstOrDefault(x => x.Action.Contains("Lock") || x.Action.Contains("Deny"));

            var unlockWindow = TimeSpan.FromSeconds(6);
            var now = DateTime.Now;

            var gateStatus = "Locked";
            if (lastUnlock is not null
                && (now - lastUnlock.Time) <= unlockWindow
                && (lastLockOrDeny is null || lastLockOrDeny.Time < lastUnlock.Time))
            {
                gateStatus = "Unlocked";
            }

            var vm = new Models.DashboardViewModel
            {
                TotalStudents = totalStudents,
                TotalStaff = totalStaff,
                TotalProvosts = totalProvosts,
                TodaysEntries = todaysEntries.Count,
                TodaysExits = todaysExits,
                TodaysFailedAttempts = todaysFailed,
                DailyUniqueStudents = uniqueStudents,
                LastLogs = lastLogs,
                LastExitLogs = lastExitLogs
            };

            if (lastGate != null)
            {
                vm.GateStatusLabel = gateStatus;
                var time = gateStatus == "Unlocked" ? lastUnlock?.Time : lastLockOrDeny?.Time ?? lastGate.Time;
                vm.GateStatusTime = time?.ToString("g") ?? lastGate.Time.ToString("g");
            }

            // Initialize unauthorized polling cursor so the banner shows only for NEW unknown fingerprints
            // after the dashboard page is opened (not for old deny logs).
            ViewBag.LastUnauthorizedId = _context.GateControlLogs
                .Where(x => x.Action.Contains("Deny"))
                .OrderByDescending(x => x.Id)
                .Select(x => x.Id)
                .FirstOrDefault();

            return View(vm);
        }

        [HttpGet]
        public async Task<IActionResult> LastUnauthorized([FromQuery] int? afterId)
        {
            if (!IsLoggedIn())
                return Unauthorized(new { success = false, message = "Not logged in" });

            var query = _context.GateControlLogs
                .Where(x => x.Action.Contains("Deny"));

            if (afterId.HasValue && afterId.Value > 0)
                query = query.Where(x => x.Id > afterId.Value);

            var last = await query
                .OrderByDescending(x => x.Id)
                .FirstOrDefaultAsync();

            if (last is null)
                return Ok(new { success = true, has = false });

            var meta = ParseMeta(last.Remarks ?? string.Empty);
            meta.TryGetValue("device", out var device);
            meta.TryGetValue("fingerId", out var fingerId);
            meta.TryGetValue("dir", out var dir);
            meta.TryGetValue("gate", out var gate);

            return Ok(new
            {
                success = true,
                has = true,
                id = last.Id,
                time = last.Time,
                deviceId = device,
                fingerId,
                direction = dir,
                gateName = gate
            });
        }
        private bool IsLoggedIn()
        {
            return !string.IsNullOrEmpty(HttpContext.Session.GetString("UserEmail"));
        }

        private static System.Collections.Generic.Dictionary<string, string> ParseMeta(string remarks)
        {
            var dict = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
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

        private static int? TryParseFingerprintSlot(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;

            var s = value.Trim();
            if (int.TryParse(s, out var direct))
                return direct;

            // Accept formats like SENSOR_ID:12 or SENSOR:12
            var idx = s.LastIndexOf(':');
            if (idx >= 0 && idx < s.Length - 1)
            {
                var tail = s.Substring(idx + 1).Trim();
                if (int.TryParse(tail, out var parsedTail))
                    return parsedTail;
            }

            // Last-resort: extract digits
            var m = Regex.Match(s, "(\\d+)(?!.*\\d)");
            if (m.Success && int.TryParse(m.Value, out var parsed))
                return parsed;

            return null;
        }

        private static System.Collections.Generic.IEnumerable<int> ExtractFingerprintSlots(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                yield break;

            var s = value.Trim();

            // Multi-slot pipe list: |12|34|56|
            if (s.Contains('|'))
            {
                foreach (Match m in Regex.Matches(s, "(\\d+)"))
                {
                    if (int.TryParse(m.Value, out var parsed) && parsed > 0)
                        yield return parsed;
                }

                yield break;
            }

            var single = TryParseFingerprintSlot(s);
            if (single.HasValue && single.Value > 0)
                yield return single.Value;
        }

        private async Task<int> GetNextFingerprintSlotAsync()
        {
            var max = 0;

            var studentSlots = await _context.Students.AsNoTracking().Select(s => s.FingerprintTemplate).ToListAsync();
            foreach (var t in studentSlots)
            {
                foreach (var slot in ExtractFingerprintSlots(t))
                    if (slot > max) max = slot;
            }

            var staffSlots = await _context.Staff.AsNoTracking().Select(s => s.FingerprintTemplate).ToListAsync();
            foreach (var t in staffSlots)
            {
                foreach (var slot in ExtractFingerprintSlots(t))
                    if (slot > max) max = slot;
            }

            var provostSlots = await _context.Provosts.AsNoTracking().Select(p => p.FingerprintTemplate).ToListAsync();
            foreach (var t in provostSlots)
            {
                foreach (var slot in ExtractFingerprintSlots(t))
                    if (slot > max) max = slot;
            }

            return max + 1;
        }

        // Start enrollment on the ESP32 by pushing a queued command into GateControlLogs.
        // The device will receive cmd=enroll with fid=<slot>, execute enrollment, then ACK back.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> StartDeviceEnroll([FromBody] StartDeviceEnrollRequest? request)
        {
            if (!IsLoggedIn())
                return Unauthorized(new { success = false, message = "Not logged in" });

            var deviceId = request?.DeviceId ?? "GATE-01";
            deviceId = string.IsNullOrWhiteSpace(deviceId) ? "GATE-01" : deviceId.Trim();

            var reserved = new System.Collections.Generic.HashSet<int>();
            foreach (var slot in ExtractFingerprintSlots(request?.CurrentTemplate))
                reserved.Add(slot);

            var nextSlot = await GetNextFingerprintSlotAsync();
            while (reserved.Contains(nextSlot))
                nextSlot++;
            if (nextSlot <= 0)
                return BadRequest(new { success = false, message = "Invalid slot" });

            // Keep remarks short (<=255)
            var remarks = $"dev={deviceId};cmd=enroll;fid={nextSlot};st=p";
            var who = HttpContext.Session.GetString("UserEmail") ?? "Admin";

            var log = new GateControlLog
            {
                Time = DateTime.Now,
                UserName = who,
                UserRole = "Admin",
                Action = "Enroll Fingerprint",
                Remarks = remarks
            };

            _context.GateControlLogs.Add(log);
            await _context.SaveChangesAsync();

            return Ok(new { success = true, deviceId, commandId = log.Id, fingerId = nextSlot });
        }

        // Poll enrollment command status.
        // st: p=pending, s=sent, d=done, f=fail
        [HttpGet]
        public async Task<IActionResult> DeviceEnrollStatus(int commandId)
        {
            if (!IsLoggedIn())
                return Unauthorized(new { success = false, message = "Not logged in" });

            if (commandId <= 0)
                return BadRequest(new { success = false, message = "commandId is required" });

            var log = await _context.GateControlLogs.AsNoTracking().FirstOrDefaultAsync(g => g.Id == commandId);
            if (log is null)
                return NotFound(new { success = false, message = "Command not found" });

            var meta = ParseMeta(log.Remarks ?? string.Empty);
            meta.TryGetValue("st", out var st);
            meta.TryGetValue("note", out var note);
            meta.TryGetValue("fid", out var fidRaw);
            if (string.IsNullOrWhiteSpace(fidRaw)) meta.TryGetValue("fingerId", out fidRaw);

            int? fid = null;
            if (int.TryParse(fidRaw, out var parsed)) fid = parsed;

            return Ok(new
            {
                success = true,
                commandId,
                state = string.IsNullOrWhiteSpace(st) ? null : st,
                fingerId = fid,
                note,
                time = log.Time,
                action = log.Action
            });
        }

        // Returns the most recent fingerprint match event coming from the ESP32 device.
        // This enables the admin UI to "capture" the sensor slot ID and save it to the user record.
        // Looks for GateControlLogs.Remarks like: device=GATE-01; fingerId=12; conf=85; ...
        [HttpGet]
        public async Task<IActionResult> DeviceLastCapture(string deviceId = "GATE-01")
        {
            if (!IsLoggedIn())
                return Unauthorized(new { success = false, message = "Not logged in" });

            if (string.IsNullOrWhiteSpace(deviceId))
                return BadRequest(new { success = false, message = "deviceId is required" });

            deviceId = deviceId.Trim();

            var last = await _context.GateControlLogs
                .OrderByDescending(g => g.Time)
                .FirstOrDefaultAsync(g => g.Remarks != null
                    && g.Remarks.Contains($"device={deviceId}")
                    && g.Remarks.Contains("fingerId="));

            if (last is null)
                return Ok(new { success = true, hasCapture = false, message = "No capture yet" });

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

            return Ok(new
            {
                success = true,
                hasCapture = true,
                fingerId,
                confidence,
                allow,
                time = last.Time,
                action = last.Action
            });
        }
        // ===== STUDENTS =====

        // List
        public async Task<IActionResult> Students(string? search, string? dept, string? session, string? hall)
        {
            if (!IsLoggedIn())
                return RedirectToAction("Login", "Account");

            var q = _context.Students.AsQueryable();

            if (!string.IsNullOrWhiteSpace(search))
            {
                var s = search.Trim();
                q = q.Where(x => x.Name.Contains(s) || x.StudentId.Contains(s) || x.RoomNo.Contains(s));
            }
            if (!string.IsNullOrWhiteSpace(dept))
                q = q.Where(x => x.Dept == dept);
            if (!string.IsNullOrWhiteSpace(session))
                q = q.Where(x => x.Session == session);
            if (!string.IsNullOrWhiteSpace(hall))
                q = q.Where(x => x.HallName == hall);

            var students = await q.OrderBy(s => s.StudentId).ToListAsync();

            ViewBag.Search = search;
            ViewBag.Dept = dept;
            ViewBag.Session = session;
            ViewBag.Hall = hall;

            return View(students);
        }

        // Add/Edit form (GET)
        [HttpGet]
        public async Task<IActionResult> StudentForm(int? id)
        {
            if (!IsLoggedIn())
            {
                TempData["Error"] = "Session expired. Please login again.";
                return RedirectToAction("Login", "Account");
            }

            if (id == null)
            {
                return View(new Student());
            }

            var student = await _context.Students.FindAsync(id.Value);
            if (student == null)
                return NotFound();

            return View(student);
        }

        // Add/Edit form (POST)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> StudentForm(Student model, IFormFile? photoFile)
        {
            if (!IsLoggedIn())
            {
                TempData["Error"] = "Session expired. Please login again, then re-submit the form.";
                return RedirectToAction("Login", "Account");
            }

            // Custom validation for room number format
            if (string.IsNullOrWhiteSpace(model.RoomNo))
            {
                ModelState.AddModelError("RoomNo", "Room number is required.");
            }
            else
            {
                // Check if room number contains both number and letter (e.g., 424-B, 424-C)
                var roomParts = model.RoomNo.Trim().Split('-');
                if (roomParts.Length != 2 ||
                    !int.TryParse(roomParts[0], out _) ||
                    roomParts[1].Length != 1 ||
                    !char.IsLetter(roomParts[1][0]))
                {
                    ModelState.AddModelError("RoomNo", "Room number must be in format: RoomNumber-Letter (e.g., 424-B, 424-C)");
                }
            }

            if (!ModelState.IsValid)
            {
                TempData["Error"] = "Please correct the errors and try again.";
                return View(model);
            }

            // Handle photo upload
            if (photoFile != null && photoFile.Length > 0)
            {
                var photoPath = await SavePhotoAsync(photoFile, "students");
                if (photoPath != null)
                    model.PhotoPath = photoPath;
            }

            try
            {
                if (model.Id == 0)
                {
                    _context.Students.Add(model);
                    TempData["Success"] = "Student added successfully!";
                }
                else
                {
                    _context.Students.Update(model);
                    TempData["Success"] = "Student updated successfully!";
                }

                await _context.SaveChangesAsync();
                return RedirectToAction(nameof(Students));
            }
            catch (Exception)
            {
                TempData["Error"] = "An error occurred while saving the student. Please try again.";
                return View(model);
            }
        }

        // Delete
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteStudent(int id)
        {
            var student = await _context.Students.FindAsync(id);
            if (student != null)
            {
                _context.Students.Remove(student);
                await _context.SaveChangesAsync();
            }

            return RedirectToAction(nameof(Students));
        }

        // ===== STAFF =====

        // List
        public async Task<IActionResult> Staff(string? search, string? workArea, string? hall)
        {
            if (!IsLoggedIn())
                return RedirectToAction("Login", "Account");

            var q = _context.Staff.AsQueryable();
            if (!string.IsNullOrWhiteSpace(search))
            {
                var s = search.Trim();
                q = q.Where(x => x.Name.Contains(s) || x.StaffId.Contains(s));
            }
            if (!string.IsNullOrWhiteSpace(workArea))
                q = q.Where(x => x.WorkArea == workArea);
            if (!string.IsNullOrWhiteSpace(hall))
                q = q.Where(x => x.HallName == hall);

            var staffList = await q.OrderBy(s => s.StaffId).ToListAsync();

            ViewBag.Search = search;
            ViewBag.WorkArea = workArea;
            ViewBag.Hall = hall;

            return View(staffList);
        }

        // Add/Edit form (GET)
        [HttpGet]
        public async Task<IActionResult> StaffForm(int? id)
        {
            if (!IsLoggedIn())
            {
                TempData["Error"] = "Session expired. Please login again.";
                return RedirectToAction("Login", "Account");
            }

            if (id == null)
            {
                return View(new Staff());
            }

            var staff = await _context.Staff.FindAsync(id.Value);
            if (staff == null)
                return NotFound();

            return View(staff);
        }

        // Add/Edit form (POST)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> StaffForm(Staff model, IFormFile? photoFile)
        {
            if (!IsLoggedIn())
                return RedirectToAction("Login", "Account");

            if (!ModelState.IsValid)
                return View(model);

            if (photoFile != null && photoFile.Length > 0)
            {
                var photoPath = await SavePhotoAsync(photoFile, "staff");
                if (photoPath != null)
                    model.PhotoPath = photoPath;
            }

            if (model.Id == 0)
            {
                _context.Staff.Add(model);
            }
            else
            {
                _context.Staff.Update(model);
            }

            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Staff));
        }
        // Delete
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteStaff(int id)
        {
            var staff = await _context.Staff.FindAsync(id);
            if (staff != null)
            {
                _context.Staff.Remove(staff);
                await _context.SaveChangesAsync();
            }

            return RedirectToAction(nameof(Staff));
        }

        // ===== PROVOSTS =====

        // List
        public async Task<IActionResult> Provosts(string? search, string? dept, string? role, string? hall)
        {
            if (!IsLoggedIn())
                return RedirectToAction("Login", "Account");

            var q = _context.Provosts.AsQueryable();
            if (!string.IsNullOrWhiteSpace(search))
            {
                var s = search.Trim();
                q = q.Where(x => x.Name.Contains(s) || x.Email.Contains(s));
            }
            if (!string.IsNullOrWhiteSpace(dept))
                q = q.Where(x => x.Dept == dept);
            if (!string.IsNullOrWhiteSpace(role))
                q = q.Where(x => x.Role == role);
            if (!string.IsNullOrWhiteSpace(hall))
                q = q.Where(x => x.HallName == hall);

            var provosts = await q.OrderBy(p => p.Name).ToListAsync();

            ViewBag.Search = search;
            ViewBag.Dept = dept;
            ViewBag.Role = role;
            ViewBag.Hall = hall;

            return View(provosts);
        }

        // ===== PROFILES =====

        [HttpGet]
        public async Task<IActionResult> StudentProfile(int id)
        {
            if (!IsLoggedIn())
                return RedirectToAction("Login", "Account");

            var student = await _context.Students.FindAsync(id);
            if (student == null)
                return NotFound();

            var provosts = await _context.Provosts
                .Where(p => p.HallName == student.HallName)
                .ToListAsync();

            ViewBag.Provosts = provosts;
            return View(student);
        }

        [HttpGet]
        public async Task<IActionResult> StaffProfile(int id)
        {
            if (!IsLoggedIn())
                return RedirectToAction("Login", "Account");

            var staff = await _context.Staff.FindAsync(id);
            if (staff == null)
                return NotFound();

            var provosts = await _context.Provosts
                .Where(p => p.HallName == staff.HallName)
                .ToListAsync();

            ViewBag.Provosts = provosts;
            return View(staff);
        }

        [HttpGet]
        public async Task<IActionResult> ProvostProfile(int id)
        {
            if (!IsLoggedIn())
                return RedirectToAction("Login", "Account");

            var provost = await _context.Provosts.FindAsync(id);
            if (provost == null)
                return NotFound();

            return View(provost);
        }

        // Add/Edit form (GET)
        [HttpGet]
        public async Task<IActionResult> ProvostForm(int? id)
        {
            if (!IsLoggedIn())
            {
                TempData["Error"] = "Session expired. Please login again.";
                return RedirectToAction("Login", "Account");
            }

            if (id == null)
            {
                return View(new Provost());
            }

            var provost = await _context.Provosts.FindAsync(id.Value);
            if (provost == null)
                return NotFound();

            return View(provost);
        }

        // Add/Edit form (POST)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ProvostForm(Provost model, IFormFile? photoFile)
        {
            if (!IsLoggedIn())
                return RedirectToAction("Login", "Account");

            if (!ModelState.IsValid)
                return View(model);

            // Enforce firstname.lastname@just.edu.bd
            var pattern = @"^[a-zA-Z]+\.[a-zA-Z]+@just\.edu\.bd$";
            if (!System.Text.RegularExpressions.Regex.IsMatch(model.Email, pattern))
            {
                ModelState.AddModelError("Email", "Email must be in the format firstname.lastname@just.edu.bd and domain must be just.edu.bd.");
                return View(model);
            }

            // Handle photo upload
            if (photoFile != null && photoFile.Length > 0)
            {
                var photoPath = await SavePhotoAsync(photoFile, "provosts");
                if (photoPath != null)
                    model.PhotoPath = photoPath;
            }

            // Save Provost
            if (model.Id == 0)
                _context.Provosts.Add(model);
            else
                _context.Provosts.Update(model);

            await _context.SaveChangesAsync();

            // Ensure there is an AppUser for this provost email
            var existingUser = await _context.AppUsers
                .FirstOrDefaultAsync(u => u.Email == model.Email);

            if (existingUser == null)
            {
                var defaultPassword = "123456"; // or generate one
                var newUser = new AppUser
                {
                    Email = model.Email,
                    Password = defaultPassword,
                    Role = model.Role
                };
                _context.AppUsers.Add(newUser);
                await _context.SaveChangesAsync();

                TempData["Info"] = $"Login account created for {model.Email} with default password: {defaultPassword}";
            }
            else
            {
                existingUser.Role = model.Role;
                _context.AppUsers.Update(existingUser);
                await _context.SaveChangesAsync();
            }

            return RedirectToAction(nameof(Provosts));
        }
        // Delete
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteProvost(int id)
        {
            var provost = await _context.Provosts.FindAsync(id);
            if (provost != null)
            {
                _context.Provosts.Remove(provost);
                await _context.SaveChangesAsync();
            }

            return RedirectToAction(nameof(Provosts));
        }

        // ===== LOGS =====

        public async Task<IActionResult> Logs()
        {
            if (!IsLoggedIn())
                return RedirectToAction("Login", "Account");
            var logs = await _context.HallEntryLogs
                .OrderByDescending(l => l.EntryTime)
                .Take(200) // limit for performance
                .ToListAsync();

            return View(logs);
        }

        [HttpGet]
        public async Task<IActionResult> ExportEntryLogsExcel()
        {
            if (!IsLoggedIn())
                return RedirectToAction("Login", "Account");

            var logs = await _context.HallEntryLogs
                .AsNoTracking()
                .OrderByDescending(l => l.EntryTime)
                .Take(200)
                .ToListAsync();

            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add("Entry Logs");

            ws.Cell(1, 1).Value = "Time";
            ws.Cell(1, 2).Value = "User ID";
            ws.Cell(1, 3).Value = "Name";
            ws.Cell(1, 4).Value = "Type";
            ws.Cell(1, 5).Value = "Hall";
            ws.Cell(1, 6).Value = "Gate";
            ws.Cell(1, 7).Value = "Score";
            ws.Cell(1, 8).Value = "Result";

            ws.Range(1, 1, 1, 8).Style.Font.Bold = true;
            ws.Range(1, 1, 1, 8).Style.Fill.BackgroundColor = XLColor.FromHtml("#F1F5F9");

            var row = 2;
            foreach (var log in logs)
            {
                ws.Cell(row, 1).Value = log.EntryTime;
                ws.Cell(row, 1).Style.DateFormat.Format = "yyyy-mm-dd hh:mm:ss";
                ws.Cell(row, 2).Value = log.UserId;
                ws.Cell(row, 3).Value = log.UserName;
                ws.Cell(row, 4).Value = log.UserType;
                ws.Cell(row, 5).Value = log.HallName;
                ws.Cell(row, 6).Value = log.GateName;
                ws.Cell(row, 7).Value = log.FingerprintScore?.ToString() ?? "";
                ws.Cell(row, 8).Value = log.Result;
                row++;
            }

            ws.Columns().AdjustToContents();

            using var ms = new MemoryStream();
            wb.SaveAs(ms);

            var fileName = $"EntryLogs_{DateTime.Now:yyyyMMdd_HHmm}.xlsx";
            return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
        }

        [HttpGet]
        public async Task<IActionResult> ExportEntryLogsPdf()
        {
            if (!IsLoggedIn())
                return RedirectToAction("Login", "Account");

            var logs = await _context.HallEntryLogs
                .AsNoTracking()
                .OrderByDescending(l => l.EntryTime)
                .Take(200)
                .ToListAsync();

            var doc = BuildEntryLogsPdfDocument(logs);
            var bytes = RenderPdf(doc);

            var fileName = $"EntryLogs_{DateTime.Now:yyyyMMdd_HHmm}.pdf";
            return File(bytes, "application/pdf", fileName);
        }

        // ===== REPORTS =====

        public async Task<IActionResult> Reports(DateTime? startDate, DateTime? endDate)
        {
            if (!IsLoggedIn())
                return RedirectToAction("Login", "Account");

            var start = (startDate ?? DateTime.Today).Date;
            var end = (endDate ?? start).Date;
            if (end < start)
                (start, end) = (end, start);

            var endExclusive = end.AddDays(1);

            var rangeEntries = await _context.HallEntryLogs
                .Where(l => l.EntryTime >= start && l.EntryTime < endExclusive)
                .OrderByDescending(l => l.EntryTime)
                .ToListAsync();

            var rangeExits = await _context.HallExitLogs
                .Where(l => l.ExitTime >= start && l.ExitTime < endExclusive)
                .OrderByDescending(l => l.ExitTime)
                .ToListAsync();

            int totalEntries = rangeEntries.Count;
            int studentEntries = rangeEntries.Count(l => l.UserType == "Student");
            int staffEntries = rangeEntries.Count(l => l.UserType == "Staff");
            int provostEntries = rangeEntries.Count(l => l.UserType == "Provost");
            int failedEntryAttempts = rangeEntries.Count(l => l.Result == "Failed");
            int uniqueStudentsEntries = rangeEntries
                .Where(l => l.UserType == "Student")
                .Select(l => l.UserId)
                .Distinct()
                .Count();

            int totalExits = rangeExits.Count;
            int studentExits = rangeExits.Count(l => l.UserType == "Student");
            int staffExits = rangeExits.Count(l => l.UserType == "Staff");
            int provostExits = rangeExits.Count(l => l.UserType == "Provost");
            int failedExitAttempts = rangeExits.Count(l => l.Result == "Failed");
            int uniqueStudentsExits = rangeExits
                .Where(l => l.UserType == "Student")
                .Select(l => l.UserId)
                .Distinct()
                .Count();

            var vm = new ReportsViewModel
            {
                StartDate = start,
                EndDate = end,
                RangeEntries = rangeEntries,
                RangeExits = rangeExits,
                TotalEntries = totalEntries,
                StudentEntries = studentEntries,
                StaffEntries = staffEntries,
                ProvostEntries = provostEntries,
                UniqueStudentsEntries = uniqueStudentsEntries,
                FailedEntryAttempts = failedEntryAttempts,
                TotalExits = totalExits,
                StudentExits = studentExits,
                StaffExits = staffExits,
                ProvostExits = provostExits,
                UniqueStudentsExits = uniqueStudentsExits,
                FailedExitAttempts = failedExitAttempts
            };

            return View(vm);
        }

        // ===== FINGERPRINT ENROLLMENT =====

        public IActionResult FingerprintEnroll()
        {
            return View();
        }

        public IActionResult AnalyzeHands()
        {
            return View();
        }

        // ===== GATE STATUS =====

        public async Task<IActionResult> GateStatus()
        {
            if (!IsLoggedIn())
                return RedirectToAction("Login", "Account");

            var recentEvents = await _context.GateControlLogs
                .OrderByDescending(g => g.Time)
                .Take(50)
                .ToListAsync();

            var lastEvent = recentEvents.FirstOrDefault();
            var lastUnlock = recentEvents.FirstOrDefault(x => x.Action.Contains("Unlock"));
            var lastDeny = recentEvents.FirstOrDefault(x => x.Action.Contains("Deny"));
            var lastLock = recentEvents.FirstOrDefault(x => x.Action.Contains("Lock"));

            // Default Locked; show Unlocked only briefly after a recent unlock event.
            var unlockWindow = TimeSpan.FromSeconds(6);
            var now = DateTime.Now;

            var status = "Locked";
            if (lastUnlock is not null
                && (now - lastUnlock.Time) <= unlockWindow
                && (lastLock is null || lastLock.Time < lastUnlock.Time)
                && (lastDeny is null || lastDeny.Time < lastUnlock.Time))
            {
                status = "Unlocked";
            }

            var vm = new GateStatusViewModel
            {
                GateName = "Main Gate",
                StatusLabel = status,
                LastEventTime = lastEvent?.Time,
                LastUnlockTime = lastUnlock?.Time,
                LastDenyTime = lastDeny?.Time,
                GeneratedAt = DateTime.Now,
                RecentEvents = recentEvents
            };

            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> GateManualUnlock(int seconds = 3)
        {
            if (!IsLoggedIn())
                return RedirectToAction("Login", "Account");

            if (seconds < 1) seconds = 1;
            if (seconds > 10) seconds = 10;

            var userEmail = HttpContext.Session.GetString("UserEmail") ?? "Admin";
            var userRole = HttpContext.Session.GetString("UserRole") ?? "Admin";

            try
            {
                _context.GateControlLogs.Add(new GateControlLog
                {
                    Time = DateTime.Now,
                    UserName = userEmail,
                    UserRole = userRole,
                    Action = $"Manual Unlock ({seconds}s)",
                    Remarks = $"dev=GATE-01;cmd=unlock;sec={seconds};st=p"
                });

                await _context.SaveChangesAsync();
                TempData["Success"] = "Unlock command sent.";
                return RedirectToAction(nameof(GateStatus));
            }
            catch
            {
                TempData["Error"] = "Failed to send unlock command.";
                return RedirectToAction(nameof(GateStatus));
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> GateEmergencyLock()
        {
            if (!IsLoggedIn())
                return RedirectToAction("Login", "Account");

            var userEmail = HttpContext.Session.GetString("UserEmail") ?? "Admin";
            var userRole = HttpContext.Session.GetString("UserRole") ?? "Admin";

            try
            {
                _context.GateControlLogs.Add(new GateControlLog
                {
                    Time = DateTime.Now,
                    UserName = userEmail,
                    UserRole = userRole,
                    Action = "Emergency Lock",
                    Remarks = "dev=GATE-01;cmd=lock;st=p"
                });

                await _context.SaveChangesAsync();
                TempData["Success"] = "Lock command sent.";
                return RedirectToAction(nameof(GateStatus));
            }
            catch
            {
                TempData["Error"] = "Failed to send lock command.";
                return RedirectToAction(nameof(GateStatus));
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> GateDisableAutoMode()
        {
            if (!IsLoggedIn())
                return RedirectToAction("Login", "Account");

            var userEmail = HttpContext.Session.GetString("UserEmail") ?? "Admin";
            var userRole = HttpContext.Session.GetString("UserRole") ?? "Admin";

            try
            {
                _context.GateControlLogs.Add(new GateControlLog
                {
                    Time = DateTime.Now,
                    UserName = userEmail,
                    UserRole = userRole,
                    Action = "Auto Mode Disabled",
                    Remarks = "dev=GATE-01;cmd=auto_off;st=p"
                });

                await _context.SaveChangesAsync();
                TempData["Success"] = "Auto mode disabled command sent.";
                return RedirectToAction(nameof(GateStatus));
            }
            catch
            {
                TempData["Error"] = "Failed to send auto mode disable command.";
                return RedirectToAction(nameof(GateStatus));
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> GateEnableAutoMode()
        {
            if (!IsLoggedIn())
                return RedirectToAction("Login", "Account");

            var userEmail = HttpContext.Session.GetString("UserEmail") ?? "Admin";
            var userRole = HttpContext.Session.GetString("UserRole") ?? "Admin";

            try
            {
                _context.GateControlLogs.Add(new GateControlLog
                {
                    Time = DateTime.Now,
                    UserName = userEmail,
                    UserRole = userRole,
                    Action = "Auto Mode Enabled",
                    Remarks = "dev=GATE-01;cmd=auto_on;st=p"
                });

                await _context.SaveChangesAsync();
                TempData["Success"] = "Auto mode enabled command sent.";
                return RedirectToAction(nameof(GateStatus));
            }
            catch
            {
                TempData["Error"] = "Failed to send auto mode enable command.";
                return RedirectToAction(nameof(GateStatus));
            }
        }

        // ===== EXIT LOGGING =====

        [HttpPost]
        public async Task<IActionResult> LogExit(string userId, string userType)
        {
            if (!IsLoggedIn())
                return Json(new { success = false, message = "Not logged in" });

            try
            {
                // Find user details based on type
                string userName = "";
                string hallName = "";

                switch (userType.ToLower())
                {
                    case "student":
                        var student = await _context.Students.FirstOrDefaultAsync(s => s.StudentId == userId);
                        if (student != null)
                        {
                            userName = student.Name;
                            hallName = student.HallName;
                        }
                        break;
                    case "staff":
                        var staff = await _context.Staff.FirstOrDefaultAsync(s => s.StaffId == userId);
                        if (staff != null)
                        {
                            userName = staff.Name;
                            hallName = staff.WorkArea; // Assuming WorkArea represents hall
                        }
                        break;
                    case "provost":
                        var provost = await _context.Provosts.FirstOrDefaultAsync(p => p.Id.ToString() == userId);
                        if (provost != null)
                        {
                            userName = provost.Name;
                            hallName = provost.HallName;
                        }
                        break;
                }

                if (string.IsNullOrEmpty(userName))
                {
                    return Json(new { success = false, message = "User not found" });
                }

                // Create exit log
                var exitLog = new HallExitLog
                {
                    UserId = userId,
                    UserName = userName,
                    UserType = userType,
                    HallName = hallName,
                    GateName = "Main Gate",
                    ExitTime = DateTime.Now,
                    Result = "Success"
                };

                _context.HallExitLogs.Add(exitLog);
                await _context.SaveChangesAsync();

                return Json(new { success = true, message = "Exit logged successfully" });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = "Error logging exit: " + ex.Message });
            }
        }

        public async Task<IActionResult> ExitLogs(DateTime? date)
        {
            if (!IsLoggedIn())
                return RedirectToAction("Login", "Account");

            var targetDate = (date ?? DateTime.Today).Date;
            var nextDate = targetDate.AddDays(1);

            var todaysExits = await _context.HallExitLogs
                .Where(l => l.ExitTime >= targetDate && l.ExitTime < nextDate)
                .OrderByDescending(l => l.ExitTime)
                .ToListAsync();

            ViewBag.SelectedDate = targetDate;
            return View(todaysExits);
        }

        [HttpGet]
        public async Task<IActionResult> ExportExitLogsExcel(DateTime? date)
        {
            if (!IsLoggedIn())
                return RedirectToAction("Login", "Account");

            var targetDate = (date ?? DateTime.Today).Date;
            var nextDate = targetDate.AddDays(1);

            var logs = await _context.HallExitLogs
                .AsNoTracking()
                .Where(l => l.ExitTime >= targetDate && l.ExitTime < nextDate)
                .OrderByDescending(l => l.ExitTime)
                .ToListAsync();

            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add("Exit Logs");

            ws.Cell(1, 1).Value = "Time";
            ws.Cell(1, 2).Value = "User ID";
            ws.Cell(1, 3).Value = "Name";
            ws.Cell(1, 4).Value = "Type";
            ws.Cell(1, 5).Value = "Hall";
            ws.Cell(1, 6).Value = "Gate";
            ws.Cell(1, 7).Value = "Score";
            ws.Cell(1, 8).Value = "Result";

            ws.Range(1, 1, 1, 8).Style.Font.Bold = true;
            ws.Range(1, 1, 1, 8).Style.Fill.BackgroundColor = XLColor.FromHtml("#F1F5F9");

            var row = 2;
            foreach (var log in logs)
            {
                ws.Cell(row, 1).Value = log.ExitTime;
                ws.Cell(row, 1).Style.DateFormat.Format = "yyyy-mm-dd hh:mm:ss";
                ws.Cell(row, 2).Value = log.UserId;
                ws.Cell(row, 3).Value = log.UserName;
                ws.Cell(row, 4).Value = log.UserType;
                ws.Cell(row, 5).Value = log.HallName;
                ws.Cell(row, 6).Value = log.GateName;
                ws.Cell(row, 7).Value = log.FingerprintScore?.ToString() ?? "";
                ws.Cell(row, 8).Value = log.Result;
                row++;
            }

            ws.Columns().AdjustToContents();

            using var ms = new MemoryStream();
            wb.SaveAs(ms);

            var fileName = $"ExitLogs_{targetDate:yyyyMMdd}.xlsx";
            return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
        }

        [HttpGet]
        public async Task<IActionResult> ExportExitLogsPdf(DateTime? date)
        {
            if (!IsLoggedIn())
                return RedirectToAction("Login", "Account");

            var targetDate = (date ?? DateTime.Today).Date;
            var nextDate = targetDate.AddDays(1);

            var logs = await _context.HallExitLogs
                .AsNoTracking()
                .Where(l => l.ExitTime >= targetDate && l.ExitTime < nextDate)
                .OrderByDescending(l => l.ExitTime)
                .ToListAsync();

            var doc = BuildExitLogsPdfDocument(logs, targetDate);
            var bytes = RenderPdf(doc);

            var fileName = $"ExitLogs_{targetDate:yyyyMMdd}.pdf";
            return File(bytes, "application/pdf", fileName);
        }

        private static Document BuildEntryLogsPdfDocument(List<HallEntryLog> logs)
        {
            var doc = new Document();
            doc.Info.Title = "Hall Entry Logs";

            var section = doc.AddSection();
            section.PageSetup.TopMargin = Unit.FromCentimeter(1.5);
            section.PageSetup.BottomMargin = Unit.FromCentimeter(1.5);
            section.PageSetup.LeftMargin = Unit.FromCentimeter(1.5);
            section.PageSetup.RightMargin = Unit.FromCentimeter(1.5);

            var title = section.AddParagraph("Hall Entry Logs");
            title.Format.Font.Size = 14;
            title.Format.Font.Bold = true;
            title.Format.SpaceAfter = Unit.FromCentimeter(0.3);

            var meta = section.AddParagraph($"Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            meta.Format.Font.Size = 8;
            meta.Format.Font.Color = Colors.Gray;
            meta.Format.SpaceAfter = Unit.FromCentimeter(0.4);

            var table = BuildLogsTable(section);
            foreach (var log in logs)
            {
                var row = table.AddRow();
                row.Cells[0].AddParagraph(log.EntryTime.ToString("yyyy-MM-dd HH:mm:ss"));
                row.Cells[1].AddParagraph(log.UserId ?? "");
                row.Cells[2].AddParagraph(log.UserName ?? "");
                row.Cells[3].AddParagraph(log.UserType ?? "");
                row.Cells[4].AddParagraph(log.HallName ?? "");
                row.Cells[5].AddParagraph(log.GateName ?? "");
                row.Cells[6].AddParagraph(log.FingerprintScore?.ToString() ?? "-");
                row.Cells[7].AddParagraph(log.Result ?? "");
            }

            return doc;
        }

        private static Document BuildExitLogsPdfDocument(List<HallExitLog> logs, DateTime date)
        {
            var doc = new Document();
            doc.Info.Title = "Hall Exit Logs";

            var section = doc.AddSection();
            section.PageSetup.TopMargin = Unit.FromCentimeter(1.5);
            section.PageSetup.BottomMargin = Unit.FromCentimeter(1.5);
            section.PageSetup.LeftMargin = Unit.FromCentimeter(1.5);
            section.PageSetup.RightMargin = Unit.FromCentimeter(1.5);

            var title = section.AddParagraph("Hall Exit Logs");
            title.Format.Font.Size = 14;
            title.Format.Font.Bold = true;
            title.Format.SpaceAfter = Unit.FromCentimeter(0.3);

            var meta = section.AddParagraph($"Date: {date:yyyy-MM-dd}    Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            meta.Format.Font.Size = 8;
            meta.Format.Font.Color = Colors.Gray;
            meta.Format.SpaceAfter = Unit.FromCentimeter(0.4);

            var table = BuildLogsTable(section);
            foreach (var log in logs)
            {
                var row = table.AddRow();
                row.Cells[0].AddParagraph(log.ExitTime.ToString("yyyy-MM-dd HH:mm:ss"));
                row.Cells[1].AddParagraph(log.UserId ?? "");
                row.Cells[2].AddParagraph(log.UserName ?? "");
                row.Cells[3].AddParagraph(log.UserType ?? "");
                row.Cells[4].AddParagraph(log.HallName ?? "");
                row.Cells[5].AddParagraph(log.GateName ?? "");
                row.Cells[6].AddParagraph(log.FingerprintScore?.ToString() ?? "-");
                row.Cells[7].AddParagraph(log.Result ?? "");
            }

            return doc;
        }

        private static Table BuildLogsTable(Section section)
        {
            var table = section.AddTable();
            table.Borders.Width = 0.25;
            table.Format.Font.Size = 8;

            table.AddColumn(Unit.FromCentimeter(3.2));
            table.AddColumn(Unit.FromCentimeter(2.2));
            table.AddColumn(Unit.FromCentimeter(3.2));
            table.AddColumn(Unit.FromCentimeter(1.8));
            table.AddColumn(Unit.FromCentimeter(2.8));
            table.AddColumn(Unit.FromCentimeter(2.4));
            table.AddColumn(Unit.FromCentimeter(1.3));
            table.AddColumn(Unit.FromCentimeter(1.6));

            var header = table.AddRow();
            header.HeadingFormat = true;
            header.Format.Font.Bold = true;
            header.Shading.Color = Colors.LightGray;
            header.Cells[0].AddParagraph("Time");
            header.Cells[1].AddParagraph("User ID");
            header.Cells[2].AddParagraph("Name");
            header.Cells[3].AddParagraph("Type");
            header.Cells[4].AddParagraph("Hall");
            header.Cells[5].AddParagraph("Gate");
            header.Cells[6].AddParagraph("Score");
            header.Cells[7].AddParagraph("Result");

            return table;
        }

        private static byte[] RenderPdf(Document doc)
        {
            var renderer = new PdfDocumentRenderer(unicode: true);
            renderer.Document = doc;
            renderer.RenderDocument();

            using var ms = new MemoryStream();
            renderer.PdfDocument.Save(ms, closeStream: false);
            return ms.ToArray();
        }

        private async Task<string?> SavePhotoAsync(IFormFile? file, string subFolder)
        {
            if (file == null || file.Length == 0)
                return null;

            // Only allow images (simple check)
            var allowedExtensions = new[] { ".jpg", ".jpeg", ".png" };
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!allowedExtensions.Contains(ext))
                return null; // or throw/ModelState error

            // Ensure upload folder exists
            var uploadRoot = Path.Combine(_env.WebRootPath, "uploads", subFolder);
            if (!Directory.Exists(uploadRoot))
                Directory.CreateDirectory(uploadRoot);

            // Generate unique filename
            var fileName = $"{Guid.NewGuid()}{ext}";
            var fullPath = Path.Combine(uploadRoot, fileName);

            using (var stream = new FileStream(fullPath, FileMode.Create))
            {
                await file.CopyToAsync(stream);
            }

            // Return relative path for use in <img src="...">
            var relativePath = $"/uploads/{subFolder}/{fileName}";
            return relativePath;
        }

    }
}