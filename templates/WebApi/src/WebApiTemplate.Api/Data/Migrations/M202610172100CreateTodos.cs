using FluentMigrator;

namespace WebApiTemplate.Api.Data.Migrations;

[Migration(202610172100)]
public sealed class M202610172100CreateTodos : Migration
{
    public override void Up()
    {
        Create.Table("todos")
            .WithColumn("id").AsGuid().PrimaryKey()
            .WithColumn("title").AsString(200).NotNullable()
            .WithColumn("is_complete").AsBoolean().NotNullable().WithDefaultValue(false);

        Create.Table("idempotency_keys")
            .WithColumn("key").AsString(128).PrimaryKey()
            .WithColumn("request_hash").AsString(64).NotNullable()
            .WithColumn("todo_id").AsGuid().NotNullable().ForeignKey("fk_idempotency_keys_todos", "todos", "id")
            .WithColumn("created_at").AsDateTimeOffset().NotNullable();
    }

    public override void Down()
    {
        Delete.Table("idempotency_keys");
        Delete.Table("todos");
    }
}
