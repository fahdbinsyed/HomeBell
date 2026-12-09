namespace HomeBell.Modules.Notifications.Contracts;

/// <summary>Creates in-app notifications (pickup status, access changes…); the push outbox delivers them.</summary>
public interface INotifier
{
    /// <summary>Text given as is (tests and internal tools). Prefer the <see cref="NotificationText"/> overload.</summary>
    Task<Guid> NotifyAsync(Guid userId, Guid? tenantId, string type, string title, string body, IReadOnlyDictionary<string, string>? data, CancellationToken cancellationToken);

    /// <summary>Text written in the recipient's language when the notification is created (ADR-0022).</summary>
    Task<Guid> NotifyAsync(Guid userId, Guid? tenantId, string type, NotificationText text, IReadOnlyDictionary<string, string>? data, CancellationToken cancellationToken);
}

/// <summary>A notification text key (packages/copy, group <c>notify</c>; constants in <c>NotifyText</c>) and its values.</summary>
public sealed record NotificationText(string Key, IReadOnlyDictionary<string, string>? Values = null);

/// <summary>
/// The language to write one person's notification in: their choice when the school offers it, else the school's
/// default; without a school, their choice or English. Implemented by Identity, which holds the person's choice.
/// </summary>
public interface INotificationLanguage
{
    Task<string> ForAsync(Guid userId, Guid? tenantId, CancellationToken cancellationToken);
}
