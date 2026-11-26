namespace ITKnowledgeBase.Services;

/// <summary>
/// The one rule a new password must meet, shared by Change password and Account &amp; settings:
/// at least <see cref="MinLength"/> characters. A new password may equal the current one.
/// </summary>
public static class PasswordPolicy
{
    /// <summary>The shortest password accepted.</summary>
    public const int MinLength = 8;

    /// <summary>The message shown when a password is refused.</summary>
    public static readonly string TooShortMessage = $"Password must be at least {MinLength} characters.";

    /// <summary>Null when the password is acceptable, else the reason it is refused.</summary>
    public static string? Validate(string? password)
        => string.IsNullOrWhiteSpace(password) || password.Length < MinLength ? TooShortMessage : null;
}
