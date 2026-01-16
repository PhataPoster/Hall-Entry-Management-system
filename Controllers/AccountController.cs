using System.Text.RegularExpressions;
using HallEntryManagement.Data;
using HallEntryManagement.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Http;

namespace HallEntryManagement.Controllers
{
    public class AccountController : Controller
    {
        private readonly ApplicationDbContext _context;

        public AccountController(ApplicationDbContext context)
        {
            _context = context;
        }

        private bool IsLoggedIn()
        {
            return !string.IsNullOrEmpty(HttpContext.Session.GetString("UserEmail"));
        }

        [HttpGet]
        public IActionResult Login()
        {
            // If already logged in, go to dashboard
            if (IsLoggedIn())
                return RedirectToAction("Dashboard", "Admin");

            return View();
        }

        [HttpPost]
        public async Task<IActionResult> Login(string email, string password)
        {
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
            {
                ViewBag.Error = "Email and password are required.";
                return View();
            }

            // Allow only firstname.lastname@just.edu.bd
            var pattern = @"^[a-zA-Z]+\.[a-zA-Z]+@just\.edu\.bd$";
            if (!Regex.IsMatch(email, pattern))
            {
                ViewBag.Error = "Email must be in the format firstname.lastname@just.edu.bd and domain must be just.edu.bd.";
                return View();
            }

            // Look up user in AppUsers table
            var user = await _context.AppUsers
                .FirstOrDefaultAsync(u => u.Email == email);

            if (user == null)
            {
                ViewBag.Error = "No account found for this email.";
                return View();
            }

            // For project/demo: plain text password comparison
            if (user.Password != password)
            {
                ViewBag.Error = "Invalid password.";
                return View();
            }

            // Mark user as logged in using session
            HttpContext.Session.SetString("UserEmail", user.Email);
            HttpContext.Session.SetString("UserRole", user.Role);

            // Try to load a related provost/staff/student photo to show in layout avatar
            var provost = await _context.Provosts.FirstOrDefaultAsync(p => p.Email == user.Email);
            if (provost != null && !string.IsNullOrEmpty(provost.PhotoPath))
            {
                HttpContext.Session.SetString("UserPhoto", provost.PhotoPath);
            }
            else
            {
                // If no provost photo, ensure session key removed
                HttpContext.Session.Remove("UserPhoto");
            }

            // After successful login: go to Dashboard
            return RedirectToAction("Dashboard", "Admin");
        }

        public IActionResult Logout()
        {
            HttpContext.Session.Clear();
            return RedirectToAction("Login");
        }

        // ===== PROFILE (Provost & Assistant Provost) =====

        [HttpGet]
        public async Task<IActionResult> Profile()
        {
            if (!IsLoggedIn())
                return RedirectToAction("Login");

            var email = HttpContext.Session.GetString("UserEmail");
            if (string.IsNullOrEmpty(email))
                return RedirectToAction("Login");

            // Find Provost record for this email
            var provost = await _context.Provosts
                .FirstOrDefaultAsync(p => p.Email == email);

            if (provost == null)
            {
                // No provost profile for this email
                ViewBag.Error = "No profile found for your account. Please contact the system administrator.";
                return View(new ProvostProfileViewModel
                {
                    Email = email
                });
            }

            var vm = new ProvostProfileViewModel
            {
                Name = provost.Name,
                Dept = provost.Dept,
                Role = provost.Role,
                Mobile = provost.Mobile,
                Email = provost.Email
            };

            // include photo path for display
            vm.PhotoPath = provost.PhotoPath;

            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Profile(ProvostProfileViewModel model)
        {
            if (!IsLoggedIn())
                return RedirectToAction("Login");

            var email = HttpContext.Session.GetString("UserEmail");
            if (string.IsNullOrEmpty(email))
                return RedirectToAction("Login");

            // Always reload provost details so profile part stays correct
            var provost = await _context.Provosts
                .FirstOrDefaultAsync(p => p.Email == email);

            if (provost == null)
            {
                ViewBag.Error = "No profile found for your account. Please contact the system administrator.";
                return View(model);
            }

            // Refresh display-only fields from DB
            model.Name = provost.Name;
            model.Dept = provost.Dept;
            model.Role = provost.Role;
            model.Mobile = provost.Mobile;
            model.Email = provost.Email;
            model.PhotoPath = provost.PhotoPath;

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            // Change password in AppUsers
            var user = await _context.AppUsers.FirstOrDefaultAsync(u => u.Email == email);
            if (user == null)
            {
                ViewBag.Error = "Login account not found. Please contact the system administrator.";
                return View(model);
            }

            // Check current password
            if (user.Password != model.CurrentPassword)
            {
                ModelState.AddModelError("CurrentPassword", "Current password is incorrect.");
                return View(model);
            }

            // Update password (plain text for demo)
            user.Password = model.NewPassword;
            _context.AppUsers.Update(user);
            await _context.SaveChangesAsync();

            TempData["ProfileMessage"] = "Your password has been changed successfully.";

            return RedirectToAction("Profile");
        }
    }
}