using System.Data;
using FluentMigrator;

namespace Todo.Api.Data.Migrations;

[Migration(202610190800)]
public sealed class M202610190800CreateTodoLists : Migration
{
    public override void Up()
    {
        Create.Table("users")
            .WithColumn("id").AsGuid().PrimaryKey()
            .WithColumn("subject").AsString(256).NotNullable().Unique("ux_users_subject")
            .WithColumn("display_name").AsString(256).NotNullable()
            .WithColumn("created_at").AsDateTimeOffset().NotNullable();

        Create.Table("todo_lists")
            .WithColumn("id").AsGuid().PrimaryKey()
            .WithColumn("owner_id").AsGuid().NotNullable().ForeignKey("fk_todo_lists_users", "users", "id").Indexed("ix_todo_lists_owner_id")
            .WithColumn("title").AsString(200).NotNullable()
            .WithColumn("created_at").AsDateTimeOffset().NotNullable();

        Create.Table("todo_items")
            .WithColumn("id").AsGuid().PrimaryKey()
            .WithColumn("list_id").AsGuid().NotNullable().ForeignKey("fk_todo_items_todo_lists", "todo_lists", "id").OnDelete(Rule.Cascade).Indexed("ix_todo_items_list_id")
            .WithColumn("title").AsString(200).NotNullable()
            .WithColumn("is_complete").AsBoolean().NotNullable().WithDefaultValue(false)
            .WithColumn("created_at").AsDateTimeOffset().NotNullable();

        Create.Table("idempotency_keys")
            .WithColumn("key").AsString(128).PrimaryKey()
            .WithColumn("request_hash").AsString(64).NotNullable()
            .WithColumn("list_id").AsGuid().NotNullable().ForeignKey("fk_idempotency_keys_todo_lists", "todo_lists", "id").OnDelete(Rule.Cascade)
            .WithColumn("created_at").AsDateTimeOffset().NotNullable();
    }

    public override void Down()
    {
        Delete.Table("idempotency_keys");
        Delete.Table("todo_items");
        Delete.Table("todo_lists");
        Delete.Table("users");
    }
}
