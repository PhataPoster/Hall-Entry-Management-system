using System;
using System.ComponentModel.DataAnnotations;

namespace HallEntryManagement.Models
{
    public class GateControlLog
    {
        public int Id { get; set; }

        public DateTime Time { get; set; }

        [MaxLength(100)]
        public string UserName { get; set; } = string.Empty;  // Who triggered manual action

        [MaxLength(50)]
        public string UserRole { get; set; } = string.Empty;  // Admin / Provost / etc.

        [MaxLength(50)]
        public string Action { get; set; } = string.Empty;    // Manual Unlock (3s), Emergency Lock, etc.

        [MaxLength(255)]
        public string? Remarks { get; set; }
    }
}