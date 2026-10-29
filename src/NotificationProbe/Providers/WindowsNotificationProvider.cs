using NotificationProbe.Core;
using Windows.ApplicationModel;
using Windows.Foundation.Metadata;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace NotificationProbe.Providers;

public sealed class WindowsNotificationProvider
{
    public static bool HasIdentity
    {
        get { try { _ = Package.Current.Id.FullName; return true; } catch { return false; } }
    }
    public static bool IsSupported => ApiInformation.IsTypePresent("Windows.UI.Notifications.Management.UserNotificationListener");
    private static UserNotificationListener Listener => UserNotificationListener.Current;
    public ListenerAccess GetAccess() => Map(Listener.GetAccessStatus());
    // Called directly by the foreground window's click handler; never from Task.Run.
    public async Task<ListenerAccess> RequestAccessAsync() => Map(await Listener.RequestAccessAsync());
    private static ListenerAccess Map(UserNotificationListenerAccessStatus status) => status switch
    {
        UserNotificationListenerAccessStatus.Allowed => ListenerAccess.Allowed,
        UserNotificationListenerAccessStatus.Denied => ListenerAccess.Denied,
        _ => ListenerAccess.Unspecified
    };

    public async Task<SnapshotResult> ReadAsync(string target, Func<bool> isAuthorized)
    {
        if (!HasIdentity || !isAuthorized() || GetAccess() != ListenerAccess.Allowed) return new([], 0);
        // The platform has no app-id query. Other app payloads must never be inspected.
        var snapshot = await Listener.GetNotificationsAsync(NotificationKinds.Toast);
        if (!isAuthorized() || GetAccess() != ListenerAccess.Allowed) return new([], 0);
        return TargetFilter.Read(snapshot.Select(n => (INotificationEnvelope)new Envelope(n)), target,
            () => isAuthorized() && GetAccess() == ListenerAccess.Allowed);
    }

    private sealed class Envelope(UserNotification notification) : INotificationEnvelope
    {
        public string AppId => notification.AppInfo.AppUserModelId;
        public NotificationSample ReadTarget()
        {
            var binding = notification.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric);
            var texts = VisibleTextLimit.Apply(binding?.GetTextElements().Select(t => t.Text ?? "") ?? []);
            return new(AppId, notification.AppInfo.DisplayInfo.DisplayName, notification.Id,
                notification.CreationTime, DateTimeOffset.Now,
                texts.Texts, TextWasTruncated: texts.Truncated);
        }
    }
}
