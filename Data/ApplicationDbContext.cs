using HallEntryManagement.Models;
using Microsoft.EntityFrameworkCore;

namespace HallEntryManagement.Data
{
    public class ApplicationDbContext : DbContext
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

        public DbSet<Student> Students { get; set; } = default!;
        public DbSet<Staff> Staff { get; set; } = default!;
        public DbSet<Provost> Provosts { get; set; } = default!;

        public DbSet<HallEntryLog> HallEntryLogs { get; set; } = default!;
        public DbSet<HallExitLog> HallExitLogs { get; set; } = default!;
        public DbSet<GateControlLog> GateControlLogs { get; set; } = default!;
        public DbSet<AppUser> AppUsers { get; set; } = default!; 
    }
}