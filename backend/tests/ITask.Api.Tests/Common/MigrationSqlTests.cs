using ITask.Api.Common.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace ITask.Api.Tests.Common;

/// <summary>
/// Raw <c>migrationBuilder.Sql(...)</c> blocks only run on SQL Server (dev and tests use SQLite with
/// EnsureCreated), so they are parsed here with the T-SQL parser to catch syntax errors, such as an
/// unbracketed reserved word used as a column name, before they reach a deploy.
/// </summary>
public class MigrationSqlTests
{
    public static TheoryData<string> Migrations()
    {
        var data = new TheoryData<string>();
        foreach (var type in MigrationTypes())
        {
            data.Add(type.Name);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Migrations))]
    public void Raw_sql_parses_as_tsql(string name)
    {
        var type = MigrationTypes().Single(t => t.Name == name);
        var migration = (Migration)Activator.CreateInstance(type)!;
        migration.ActiveProvider = "Microsoft.EntityFrameworkCore.SqlServer";

        var sql = migration.UpOperations.Concat(migration.DownOperations).OfType<SqlOperation>().Select(o => o.Sql);
        foreach (var statement in sql)
        {
            new TSql160Parser(initialQuotedIdentifiers: true).Parse(new StringReader(statement), out var errors);
            Assert.True(errors.Count == 0, $"{name}: {string.Join("; ", errors.Select(e => $"line {e.Line}: {e.Message}"))}\n{statement}");
        }
    }

    [Fact]
    public void Parser_rejects_an_unbracketed_reserved_column()
    {
        new TSql160Parser(true).Parse(new StringReader("INSERT INTO T (Id, Trigger) VALUES (1, 2);"), out var errors);
        Assert.NotEmpty(errors);
    }

    private static IEnumerable<Type> MigrationTypes() =>
        typeof(AppDbContext).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(Migration)) && !t.IsAbstract)
            .OrderBy(t => t.Name, StringComparer.Ordinal);
}
