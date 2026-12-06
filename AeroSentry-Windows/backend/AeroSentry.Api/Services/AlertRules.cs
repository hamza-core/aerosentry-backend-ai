using AeroSentry.Api.Models;

namespace AeroSentry.Api.Services;

// The rules of an alert's life, in one place:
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

    // May this action be done on an alert that has this status now?
    public static bool IsAllowed(string action, string status)
    {
        var isNew = status == AlertStatus.New;
        var isNewOrAcknowledged = isNew || status == AlertStatus.Acknowledged;

        if (action == Acknowledge)
        {
            return isNew;
        }
        if (action == Close)
        {
            return isNewOrAcknowledged || status == AlertStatus.Escalated;
        }
        // MarkFalseAlarm, Escalate and ConfirmAuthorized
        return isNewOrAcknowledged;
    }

    // The status the alert gets after the action.
    public static string NewStatus(string action)
    {
        switch (action)
        {
            case Acknowledge: return AlertStatus.Acknowledged;
            case MarkFalseAlarm: return AlertStatus.FalseAlarm;
            case Close: return AlertStatus.Closed;
            case Escalate: return AlertStatus.Escalated;
            case ConfirmAuthorized: return AlertStatus.ConfirmedAuthorized;
            default: throw new ArgumentException("Unknown alert action: " + action);
        }
    }
}
