using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;

namespace HmmReborn.Api.Data;

/// <summary>
/// Brings an existing database up to the current model without losing data: creates missing tables (with their
/// indexes and foreign keys) and adds missing columns. EF generates the SQL, so it works on SQLite and MySQL alike.
/// It never drops or changes anything. (Move to EF migrations once the schema needs renames or type changes.)
/// </summary>
public static class SchemaUpgrade
{
    public static void Run(AppDbContext db, ILogger log)
    {
        db.Database.EnsureCreated(); // empty database: everything at once

        bool mySql = db.Database.ProviderName?.Contains("MySql", StringComparison.OrdinalIgnoreCase) == true;
        var model = db.GetService<IDesignTimeModel>().Model.GetRelationalModel();
        var existing = new HashSet<string>(Query(db, mySql
            ? "SELECT TABLE_NAME AS Value FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE()"
            : "SELECT name AS Value FROM sqlite_master WHERE type = 'table'"), StringComparer.OrdinalIgnoreCase);

        var ops = new List<MigrationOperation>();

        // Missing tables: EF's own "create everything" plan, filtered to those tables.
        var create = db.GetService<IMigrationsModelDiffer>().GetDifferences(null, model);
        var missing = new HashSet<string>(model.Tables.Select(t => t.Name).Where(n => !existing.Contains(n)), StringComparer.OrdinalIgnoreCase);
        foreach (var op in create)
        {
            if (op is CreateTableOperation ct && missing.Contains(ct.Name)) ops.Add(ct);
            else if (op is CreateIndexOperation ci && missing.Contains(ci.Table)) ops.Add(ci);
            else if (op is AddForeignKeyOperation fk && missing.Contains(fk.Table)) ops.Add(fk);
        }

        // Missing columns on existing tables.
        foreach (var table in model.Tables.Where(t => existing.Contains(t.Name)))
        {
            var have = new HashSet<string>(Query(db, mySql
                ? $"SELECT COLUMN_NAME AS Value FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = '{table.Name}'"
                : $"SELECT name AS Value FROM pragma_table_info('{table.Name}')"), StringComparer.OrdinalIgnoreCase);
            foreach (var col in table.Columns.Where(c => !have.Contains(c.Name)))
            {
                var mapping = col.StoreTypeMapping;
                var clr = mapping.ClrType;
                ops.Add(new AddColumnOperation
                {
                    Table = table.Name,
                    Name = col.Name,
                    ClrType = clr,
                    ColumnType = col.StoreType,
                    IsNullable = col.IsNullable,
                    // Existing rows need a value for a NOT NULL column.
                    DefaultValue = col.IsNullable ? null : (clr == typeof(string) ? "" : clr.IsValueType ? Activator.CreateInstance(clr) : null),
                });
            }
        }

        if (ops.Count == 0) return;
        var commands = db.GetService<IMigrationsSqlGenerator>().Generate(ops, db.GetService<IDesignTimeModel>().Model);
        var conn = db.GetService<IRelationalConnection>();
        db.GetService<IMigrationCommandExecutor>().ExecuteNonQuery(commands, conn);
        foreach (var op in ops)
            log.LogInformation("schema: {Op}", op switch
            {
                CreateTableOperation t => $"table {t.Name} created",
                AddColumnOperation c => $"column {c.Table}.{c.Name} added",
                CreateIndexOperation i => $"index {i.Name} created",
                AddForeignKeyOperation f => $"foreign key {f.Name} created",
                _ => op.GetType().Name,
            });
    }

    private static List<string> Query(AppDbContext db, string sql) =>
        db.Database.SqlQueryRaw<string>(sql).ToList();
}
