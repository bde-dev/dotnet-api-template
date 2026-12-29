using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Todo.Api.Features.Lists;

public sealed class TodoListConfiguration : IEntityTypeConfiguration<TodoList>
{
    public void Configure(EntityTypeBuilder<TodoList> builder)
    {
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Title).HasMaxLength(200).IsRequired();
        builder.Property(l => l.OwnerId).IsRequired();
        builder.HasIndex(l => l.OwnerId);
        builder.HasOne<User>().WithMany().HasForeignKey(l => l.OwnerId);
        builder.Property(l => l.CreatedAt).IsRequired();
    }
}
