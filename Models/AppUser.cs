using System.ComponentModel.DataAnnotations;

namespace HallEntryManagement.Models
{
    public class AppUser
    {
        public int Id { get; set; }

        [Required, MaxLength(150)]
        [EmailAddress]
        public string Email { get; set; } = string.Empty;  // firstname.lastname@just.edu.bd

        [Required, MaxLength(200)]
        public string Password { get; set; } = string.Empty; // for now: store plain text (for demo)

        [MaxLength(50)]
        public string Role { get; set; } = "Provost"; // e.g. Provost / AssistantProvost / Admin
    }
}