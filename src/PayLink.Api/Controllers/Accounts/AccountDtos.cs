using System.ComponentModel.DataAnnotations;

using PayLink.Accounts;

namespace PayLink.Api.Controllers;

public record RegisterAccountRequest(
    [Required, StringLength(100)] string FullName,
    [Required, EmailAddress] string Email,
    [Required, Phone] string PhoneNumber,
    [Required, StringLength(100, MinimumLength = 8)] string Password,
    [Required, RegularExpression("^Customer$")] string Role);   

public record RegisterAgentRequest(                           
    [Required, StringLength(100)] string FullName,
    [Required, EmailAddress] string Email,
    [Required, Phone] string PhoneNumber,
    [Required, StringLength(100, MinimumLength = 8)] string Password);

public record BlockAccountRequest(
    [Required, StringLength(200)] string Reason);

public record AccountResponse(
    Guid Id, string FullName, string Email, string PhoneNumber,
    string Role, string VerificationLevel, string Status, DateTimeOffset CreatedAt)
{
    public static AccountResponse From(AccountView a) => new(
        a.Id, a.FullName, a.Email, a.PhoneNumber,
        a.Role.ToString(), a.VerificationLevel.ToString(), a.Status.ToString(), a.CreatedAt);
}