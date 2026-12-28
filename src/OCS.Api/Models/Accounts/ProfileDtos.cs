using System.ComponentModel.DataAnnotations;

namespace OCS.Api.Models.Accounts;

public sealed record UpdateOwnProfileRequest(
    [property: Required, StringLength(150)] string FullName,
    [property: Required, RegularExpression(@"^0[0-9]{9}$")] string PhoneNumber);
