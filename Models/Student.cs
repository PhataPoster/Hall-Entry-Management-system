using System.ComponentModel.DataAnnotations;

namespace HallEntryManagement.Models
{
    public class Student
    {
        public int Id { get; set; }  // Primary key

        [Required, MaxLength(50)]
        public string StudentId { get; set; } = string.Empty;  // e.g. S-2021001

        [Required, MaxLength(100)]
        public string Name { get; set; } = string.Empty;

        [MaxLength(50)]
        public string Dept { get; set; } = string.Empty;

        [MaxLength(20)]
        public string Session { get; set; } = string.Empty;    // e.g. 2020-21

        [MaxLength(100)]
        public string HallName { get; set; } = string.Empty;

        [Required, MaxLength(20)]
        public string RoomNo { get; set; } = string.Empty;

        [MaxLength(20)]
        public string Mobile { get; set; } = string.Empty;

        [MaxLength(255)]
        public string? PhotoPath { get; set; }                 // store file path or URL

        public string? FingerprintTemplate { get; set; }       // later can be BLOB/base64
    }
}