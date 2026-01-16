using System.ComponentModel.DataAnnotations;

namespace HallEntryManagement.Models
{
    public class Provost
    {
        public int Id { get; set; } // PK

        [Required, MaxLength(100)]
        public string Name { get; set; } = string.Empty;

        [MaxLength(50)]
        public string Dept { get; set; } = string.Empty;

        [MaxLength(100)]
        public string HallName { get; set; } = string.Empty;

        [MaxLength(20)]
        public string Mobile { get; set; } = string.Empty;

        [Required, MaxLength(50)]
        public string Role { get; set; } = "Provost"; // Provost / Assistant Provost

        [Required, MaxLength(150)]
        [EmailAddress]
        public string Email { get; set; } = string.Empty;    // firstname.lastname@just.edu.bd

        [MaxLength(255)]
        public string? PhotoPath { get; set; }

        public string? FingerprintTemplate { get; set; }
    }
}