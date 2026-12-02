using System.ComponentModel.DataAnnotations;

namespace OCS.Api.Models.Auth;

public sealed record AccountDeletionRequest(
    [Required, MaxLength(70), BcryptPassword] string CurrentPassword,
    [Required, RegularExpression(@"^(no_longer_needed|difficult_to_use|service_experience|privacy|other)$")] string Reason,
    [MaxLength(1000)] string? Feedback);

