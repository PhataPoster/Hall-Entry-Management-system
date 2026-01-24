using System;
using System.Collections.Generic;

namespace HallEntryManagement.Models
{
    public sealed class GateStatusViewModel
    {
        public string GateName { get; set; } = "Main Gate";

        /// <summary>
        /// Derived state based on latest GateControlLog action.
        /// </summary>
        public string StatusLabel { get; set; } = "Unknown"; // Unlocked / Locked / Unknown

        public DateTime? LastEventTime { get; set; }
        public DateTime? LastUnlockTime { get; set; }
        public DateTime? LastDenyTime { get; set; }
        public DateTime GeneratedAt { get; set; } = DateTime.Now;

        public List<GateControlLog> RecentEvents { get; set; } = new();
    }
}
