namespace AeroSentry.Api.Services;

// API action codes. SQL Server stores and enforces the transition rules:
//
//   New --acknowledge--> Acknowledged
//   New / Acknowledged --mark-false-alarm--> FalseAlarm        (final)
//   New / Acknowledged / Escalated --close--> Closed           (final)
//   New / Acknowledged --escalate--> Escalated                 (admin only)
//   New / Acknowledged --confirm-authorized--> ConfirmedAuthorized   (final: "I looked, this is an authorized person")
//
// FalseAlarm, Closed and ConfirmedAuthorized are final: nothing can change them any more.
public static class AlertRules
{
    public const string Acknowledge = "Acknowledge";
    public const string MarkFalseAlarm = "MarkFalseAlarm";
    public const string Close = "Close";
    public const string Escalate = "Escalate";
    public const string ConfirmAuthorized = "ConfirmAuthorized";
}
