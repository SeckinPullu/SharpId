using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace SharpId.Api.Models;

/// <summary>A page that asks the user to confirm their email and offers to send the link again.</summary>
public sealed class ResendConfirmationViewModel
{
    /// <summary>Names the user when there is no session; protected and short-lived.</summary>
    public string? Ticket { get; set; }

    [BindNever]
    public bool Resent { get; set; }

    /// <summary>The page was open too long to name the user, who signs in again for a new link.</summary>
    [BindNever]
    public bool TicketExpired { get; set; }
}
