using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Todo.Api.Features.Items;

public sealed class TodoItemConfiguration : IEntityTypeConfiguration<TodoItem>
{
    public void Configure(EntityTypeBuilder<TodoItem> builder)
    {
        builder.HasKey(i => i.Id);
        builder.Property(i => i.Title).HasMaxLength(200).IsRequired();
        builder.Property(i => i.ListId).IsRequired();
        builder.HasIndex(i => i.ListId);
        builder.HasOne<TodoList>().WithMany().HasForeignKey(i => i.ListId);
        builder.Property(i => i.IsComplete).IsRequired();
        builder.Property(i => i.CreatedAt).IsRequired();
    }
}
