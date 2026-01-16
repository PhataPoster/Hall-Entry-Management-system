using System.ComponentModel.DataAnnotations;

namespace HallEntryManagement.Models
{
    public class Staff
    {
        public int Id { get; set; } // PK

        [Required, MaxLength(50)]
        public string StaffId { get; set; } = string.Empty; // e.g. ST-001

        [Required, MaxLength(100)]
        public string Name { get; set; } = string.Empty;

        [MaxLength(100)]
        public string WorkArea { get; set; } = string.Empty; // Security, Kitchen, Cleaning...

        [MaxLength(100)]
        public string HallName { get; set; } = string.Empty;

        [MaxLength(20)]
        public string Mobile { get; set; } = string.Empty;

        [MaxLength(255)]
        public string? PhotoPath { get; set; } // optional

        public string? FingerprintTemplate { get; set; } // optional
    }
}