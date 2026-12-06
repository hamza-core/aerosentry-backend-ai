using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AeroSentry.Api.Migrations;

// The "Employee" category no longer exists. People who had it are relabelled; nothing is deleted.
public partial class RelabelEmployeeAsOther : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Old alerts keep the category they were raised with: that is history.
        migrationBuilder.Sql("UPDATE AuthorizedPeople SET Category = 'Other' WHERE Category = 'Employee';");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Not reversible: afterwards nobody can tell which "Other" people were employees before.
    }
}
