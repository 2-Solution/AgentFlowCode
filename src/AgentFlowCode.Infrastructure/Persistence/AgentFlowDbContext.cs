namespace AgentFlowCode.Infrastructure.Persistence;

using AgentFlowCode.Domain;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// EF Core database context for the workflow store.
/// </summary>
public sealed class AgentFlowDbContext(DbContextOptions<AgentFlowDbContext> options)
    : DbContext(options)
{
    public DbSet<TaskItem> Tasks => this.Set<TaskItem>();

    public DbSet<WorkflowDefinition> WorkflowDefinitions => this.Set<WorkflowDefinition>();

    public DbSet<WorkflowRun> WorkflowRuns => this.Set<WorkflowRun>();

    public DbSet<NodeRun> NodeRuns => this.Set<NodeRun>();

    public DbSet<AgentQuestion> AgentQuestions => this.Set<AgentQuestion>();

    public DbSet<RunEvent> RunEvents => this.Set<RunEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TaskItem>(task =>
        {
            task.ToTable("tasks");
            task.HasKey(t => t.Id);
            task.Property(t => t.Name).HasMaxLength(200).IsRequired();
            task.Property(t => t.Description).HasMaxLength(2000);
            task.HasOne(t => t.Definition)
                .WithOne()
                .HasForeignKey<WorkflowDefinition>(d => d.TaskId)
                .OnDelete(DeleteBehavior.Cascade);
            task.HasMany(t => t.Runs)
                .WithOne()
                .HasForeignKey(r => r.TaskId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<WorkflowDefinition>(entity =>
        {
            entity.ToTable("workflow_definitions");
            entity.HasKey(d => d.Id);
            entity.Property(d => d.Yaml).IsRequired();
            entity.Property(d => d.WorkflowId).HasMaxLength(200);
            entity.Property(d => d.Title).HasMaxLength(200);
        });

        modelBuilder.Entity<WorkflowRun>(entity =>
        {
            entity.ToTable("workflow_runs");
            entity.HasKey(r => r.Id);
            entity.Property(r => r.State).HasConversion<string>().HasMaxLength(32);
            entity.Property(r => r.CurrentNodeId).HasMaxLength(200);
            entity.Property(r => r.FinalOutput);
            entity.Property(r => r.ErrorMessage);
            entity.HasMany(r => r.NodeRuns)
                .WithOne()
                .HasForeignKey(n => n.RunId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasMany(r => r.Questions)
                .WithOne()
                .HasForeignKey(q => q.RunId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasMany(r => r.Events)
                .WithOne()
                .HasForeignKey(e => e.RunId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<NodeRun>(entity =>
        {
            entity.ToTable("node_runs");
            entity.HasKey(n => n.Id);
            entity.Property(n => n.NodeId).HasMaxLength(200).IsRequired();
            entity.Property(n => n.Title).HasMaxLength(200);
            entity.Property(n => n.Role).HasMaxLength(64);
            entity.Property(n => n.State).HasConversion<string>().HasMaxLength(32);
            entity.Property(n => n.Output);
            entity.Property(n => n.ErrorMessage);
            entity.HasIndex(n => new { n.RunId, n.NodeId });
        });

        modelBuilder.Entity<AgentQuestion>(entity =>
        {
            entity.ToTable("agent_questions");
            entity.HasKey(q => q.Id);
            entity.Property(q => q.NodeId).HasMaxLength(200).IsRequired();
            entity.Property(q => q.Prompt).HasMaxLength(2000);
            entity.Property(q => q.ChoicesJson).HasMaxLength(2000);
            entity.Property(q => q.Mode).HasConversion<string>().HasMaxLength(16);
            entity.Property(q => q.Answer).HasMaxLength(200);
        });

        modelBuilder.Entity<RunEvent>(entity =>
        {
            entity.ToTable("run_events");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.NodeId).HasMaxLength(200);
            entity.Property(e => e.Type).HasMaxLength(64).IsRequired();
            entity.Property(e => e.Message).HasMaxLength(4000);
            entity.Property(e => e.PayloadJson);
            entity.HasIndex(e => new { e.RunId, e.Timestamp });
        });
    }
}
