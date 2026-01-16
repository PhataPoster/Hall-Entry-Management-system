using HallEntryManagement.Data;
using HallEntryManagement.Models;
using Microsoft.AspNetCore.Hosting;  // <-- for IWebHostEnvironment
using Microsoft.AspNetCore.Http;     // <-- for IFormFile, Session
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
namespace HallEntryManagement.Controllers
{
    public class AdminController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly IWebHostEnvironment _env;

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

            // Gate status from last action
            var lastGate = _context.GateControlLogs
                .OrderByDescending(g => g.Time)
                .FirstOrDefault();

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
                vm.GateStatusLabel = lastGate.Action;
                vm.GateStatusTime = lastGate.Time.ToString("g");
            }

            return View(vm);
        }
        private bool IsLoggedIn()
        {
            return !string.IsNullOrEmpty(HttpContext.Session.GetString("UserEmail"));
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
                return RedirectToAction("Login", "Account");

            // Custom validation for room number format
            if (!string.IsNullOrWhiteSpace(model.RoomNo))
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
                .OrderBy(l => l.EntryTime)
                .ToListAsync();

            var rangeExits = await _context.HallExitLogs
                .Where(l => l.ExitTime >= start && l.ExitTime < endExclusive)
                .OrderBy(l => l.ExitTime)
                .ToListAsync();

            int totalEntries = rangeEntries.Count;
            int totalExits = rangeExits.Count;
            int staffEntries = rangeEntries.Count(l => l.UserType == "Staff");
            int failedAttempts = rangeEntries.Count(l => l.Result == "Failed");
            int uniqueStudents = rangeEntries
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
                TotalExits = totalExits,
                StaffEntries = staffEntries,
                FailedAttempts = failedAttempts,
                UniqueStudents = uniqueStudents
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
            var recentActions = await _context.GateControlLogs
                .OrderByDescending(g => g.Time)
                .Take(10)
                .ToListAsync();

            return View(recentActions);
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