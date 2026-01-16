using System;
using System.ComponentModel.DataAnnotations;

namespace HallEntryManagement.Models
{
    public class HallEntryLog
    {
        public int Id { get; set; }

        [MaxLength(50)]
        public string UserId { get; set; } = string.Empty;    // S-2021001, ST-001, etc.

        [MaxLength(100)]
        public string UserName { get; set; } = string.Empty;

        [MaxLength(20)]
        public string UserType { get; set; } = string.Empty;  // Student / Staff / Provost / Unknown

        [MaxLength(100)]
        public string HallName { get; set; } = string.Empty;

        [MaxLength(100)]
        public string GateName { get; set; } = "Main Gate";

        public DateTime EntryTime { get; set; }

        public int? FingerprintScore { get; set; }            // null if unknown

        [MaxLength(20)]
        public string Result { get; set; } = "Success";       // Success / Failed
    }
}