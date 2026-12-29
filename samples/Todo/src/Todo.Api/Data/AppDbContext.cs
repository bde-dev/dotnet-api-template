using Microsoft.EntityFrameworkCore;

namespace Todo.Api.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options, CallerScope caller) : DbContext(options), IOwnershipContext
{
    public Guid? CallerId => caller.Id;

    public DbSet<User> Users => Set<User>();

    public DbSet<TodoList> TodoLists => Set<TodoList>();

    public DbSet<TodoItem> TodoItems => Set<TodoItem>();

    public DbSet<IdempotencyKey> IdempotencyKeys => Set<IdempotencyKey>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new UserConfiguration());
        modelBuilder.ApplyConfiguration(new TodoListConfiguration());
        modelBuilder.ApplyConfiguration(new TodoItemConfiguration());
        modelBuilder.ApplyConfiguration(new IdempotencyKeyConfiguration());
        modelBuilder.ApplyOwnership(this);
    }
}
