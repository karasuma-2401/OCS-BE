using System.ComponentModel.DataAnnotations;

namespace OCS.Api.Models.Auth;

public sealed record ChangePasswordRequest(
    [Required, MaxLength(70), BcryptPassword] string CurrentPassword,
    [Required, BcryptPassword,
     RegularExpression(@"^(?=.*[a-z])(?=.*[A-Z])(?=.*[\d\W]).{8,70}$",
         ErrorMessage = "Mật khẩu cần 8–70 ký tự, có chữ hoa, chữ thường và số hoặc ký tự đặc biệt.")]
    string NewPassword);
