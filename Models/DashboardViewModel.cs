using System.Collections.Generic;

namespace HallEntryManagement.Models
{
    public class DashboardViewModel
    {
        public int TotalStudents { get; set; }
        public int TotalStaff { get; set; }
        public int TotalProvosts { get; set; }

        public int TodaysEntries { get; set; }
        public int TodaysExits { get; set; }
        public int TodaysFailedAttempts { get; set; }
        public int DailyUniqueStudents { get; set; }

        public string? GateStatusLabel { get; set; }
        public string? GateStatusTime { get; set; }

        public List<HallEntryLog> LastLogs { get; set; } = new List<HallEntryLog>();
        public List<HallExitLog> LastExitLogs { get; set; } = new List<HallExitLog>();
    }
}
