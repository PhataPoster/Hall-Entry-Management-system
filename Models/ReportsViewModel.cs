using System;
using System.Collections.Generic;

namespace HallEntryManagement.Models
{
    public class ReportsViewModel
    {
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }

        public IList<HallEntryLog> RangeEntries { get; set; } = new List<HallEntryLog>();
        public IList<HallExitLog> RangeExits { get; set; } = new List<HallExitLog>();

        public int TotalEntries { get; set; }
        public int StudentEntries { get; set; }
        public int StaffEntries { get; set; }
        public int ProvostEntries { get; set; }
        public int UniqueStudentsEntries { get; set; }
        public int FailedEntryAttempts { get; set; }

        public int TotalExits { get; set; }
        public int StudentExits { get; set; }
        public int StaffExits { get; set; }
        public int ProvostExits { get; set; }
        public int UniqueStudentsExits { get; set; }
        public int FailedExitAttempts { get; set; }
    }
}