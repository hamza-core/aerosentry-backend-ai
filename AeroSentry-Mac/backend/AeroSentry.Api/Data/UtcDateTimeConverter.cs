using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace AeroSentry.Api.Data;

// Every DateTime in this database is UTC, but SQL Server's datetime2 column does not remember that: a value read back
// has no "kind", so the JSON had no "Z" and the apps showed UTC as if it were local time. This puts the label back on
// every value that is read. The value saved in the database is not changed.
public class UtcDateTimeConverter : ValueConverter<DateTime, DateTime>
{
    public UtcDateTimeConverter()
        : base(toDatabase => toDatabase, fromDatabase => DateTime.SpecifyKind(fromDatabase, DateTimeKind.Utc))
    {
    }
}
