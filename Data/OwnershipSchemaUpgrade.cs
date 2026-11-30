using Microsoft.EntityFrameworkCore;

namespace WebApplication1.Data;

public static class OwnershipSchemaUpgrade
{
    private static readonly (string Table, string Index)[] OwnedTables =
    [
        ("Assessments", "IX_Assessments_OwnerId"),
        ("AssessmentDrafts", "IX_AssessmentDrafts_OwnerId"),
        ("StudyDocuments", "IX_StudyDocuments_OwnerId"),
        ("CalendarEvents", "IX_CalendarEvents_OwnerId")
    ];

    public static async Task ApplyAsync(StudyflowDbContext db, CancellationToken cancellationToken = default)
    {
        var connection = db.Database.GetDbConnection();
        var openedHere = connection.State != System.Data.ConnectionState.Open;
        if (openedHere) await connection.OpenAsync(cancellationToken);

        try
        {
            foreach (var (table, index) in OwnedTables)
            {
                var hasOwnerColumn = false;
                await using (var command = connection.CreateCommand())
                {
                    command.CommandText = $"PRAGMA table_info(\"{table}\")";
                    await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                    while (await reader.ReadAsync(cancellationToken))
                    {
                        if (reader.GetString(1) == "OwnerId")
                        {
                            hasOwnerColumn = true;
                            break;
                        }
                    }
                }

                if (!hasOwnerColumn)
                {
                    await using var alter = connection.CreateCommand();
                    alter.CommandText = $"ALTER TABLE \"{table}\" ADD COLUMN \"OwnerId\" TEXT NULL";
                    await alter.ExecuteNonQueryAsync(cancellationToken);
                }

                await using var createIndex = connection.CreateCommand();
                createIndex.CommandText = $"CREATE INDEX IF NOT EXISTS \"{index}\" ON \"{table}\" (\"OwnerId\")";
                await createIndex.ExecuteNonQueryAsync(cancellationToken);
            }
        }
        finally
        {
            if (openedHere) await connection.CloseAsync();
        }
    }
}
