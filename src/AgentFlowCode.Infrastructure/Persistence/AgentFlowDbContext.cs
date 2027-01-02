namespace AgentFlowCode.Infrastructure.Persistence;

using AgentFlowCode.Domain;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// EF Core database context for the workflow store: the workflow catalog,
/// inference servers, projects (repositories, backlogs, backlog items) and
/// the run aggregates (tasks, runs, node runs, questions, events).
/// </summary>
public sealed class AgentFlowDbContext(DbContextOptions<AgentFlowDbContext> options)
    : DbContext(options)
{
    public DbSet<WorkflowDefinition> Workflows => this.Set<WorkflowDefinition>();

    public DbSet<InferenceSystem> InferenceSystems => this.Set<InferenceSystem>();

    public DbSet<Project> Projects => this.Set<Project>();

    public DbSet<TaskItem> Tasks => this.Set<TaskItem>();

    public DbSet<BacklogItem> BacklogItems => this.Set<BacklogItem>();

    public DbSet<BacklogWorkflowMapping> BacklogWorkflowMappings => this.Set<BacklogWorkflowMapping>();

    public DbSet<WorkflowRun> WorkflowRuns => this.Set<WorkflowRun>();

    public DbSet<NodeRun> NodeRuns => this.Set<NodeRun>();

    public DbSet<AgentQuestion> AgentQuestions => this.Set<AgentQuestion>();

    public DbSet<WorkflowRevision> WorkflowRevisions => this.Set<WorkflowRevision>();

    public DbSet<User> Users => this.Set<User>();

    public DbSet<UserSession> UserSessions => this.Set<UserSession>();

    public DbSet<RunStep> RunSteps => this.Set<RunStep>();

    public DbSet<EventMark> EventMarks => this.Set<EventMark>();

    public DbSet<Runner> Runners => this.Set<Runner>();

    public DbSet<RunEvent> RunEvents => this.Set<RunEvent>();

    /// <summary>Without it a change inside the list would not be seen.</summary>
    private static readonly Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<List<string>> Lines = new(
        (a, b) => a == b || (a != null && b != null && a.SequenceEqual(b)), v => v.Aggregate(0, HashCode.Combine), v => v.ToList());

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<WorkflowDefinition>(entity =>
        {
            entity.ToTable("workflows");
            entity.HasKey(d => d.Id);
            entity.Property(d => d.Name).HasMaxLength(200).IsRequired();
            entity.Property(d => d.Description).HasMaxLength(2000);
            entity.Property(d => d.Version).HasMaxLength(40);
            entity.Property(d => d.Revision).IsConcurrencyToken();
            entity.Property(d => d.Yaml).IsRequired();
            entity.Property(d => d.WorkflowId).HasMaxLength(200);
            entity.Property(d => d.Title).HasMaxLength(200);
            // Project-scoped custom workflow (ADR 0020): soft reference to
            // the owning project, no foreign key (see the ADR).
            entity.Property(d => d.ProjectId);
            entity.HasIndex(d => d.ProjectId);
            entity.HasIndex(d => d.Name);
        });

        modelBuilder.Entity<InferenceSystem>(entity =>
        {
            entity.ToTable("inference_systems");
            entity.HasKey(i => i.Id);
            entity.Property(i => i.Name).HasMaxLength(200).IsRequired();
            entity.Property(i => i.Type).HasMaxLength(64).IsRequired();
            entity.Property(i => i.BaseUrl).HasMaxLength(500).IsRequired();
            entity.Property(i => i.DefaultModel).HasMaxLength(200).IsRequired();
            entity.Property(i => i.Models).HasConversion(
                v => string.Join('\n', v),
                v => v.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList(), Lines);
            entity.Property(i => i.ApiKeyEnvVar).HasMaxLength(200);
            entity.Property(i => i.Notes).HasMaxLength(2000);
            entity.HasIndex(i => i.Name).IsUnique();
        });

        modelBuilder.Entity<Project>(entity =>
        {
            entity.ToTable("projects");
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Name).HasMaxLength(200).IsRequired();
            entity.Property(p => p.Description).HasMaxLength(2000);
            // Project workflow assignment (ADR 0020): soft reference to a
            // catalog workflow, no foreign key (a workflow can be deleted
            // without blocking, the assignment then resolves to nothing).
            entity.Property(p => p.DefaultWorkflowId);
            // Task automation rules (ADR 0023).
            entity.Property(p => p.AutoCreateTasks).IsRequired();
            entity.Property(p => p.RequiredItemState).HasConversion<string>().HasMaxLength(16);
            entity.Property(p => p.StartMode).HasConversion<string>().HasMaxLength(16);
            entity.HasMany(p => p.Repositories)
                .WithOne()
                .HasForeignKey(r => r.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasMany(p => p.Backlogs)
                .WithOne()
                .HasForeignKey(b => b.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ProjectRepository>(entity =>
        {
            entity.ToTable("project_repositories");
            entity.HasKey(r => r.Id);
            entity.Property(r => r.Name).HasMaxLength(200).IsRequired();
            entity.Property(r => r.SourceType).HasConversion<string>().HasMaxLength(16);
            entity.Property(r => r.Location).HasMaxLength(500).IsRequired();
            entity.Property(r => r.DefaultBranch).HasMaxLength(200);
            entity.Property(r => r.TokenEnvVar).HasMaxLength(200);
            entity.HasOne<Connection>().WithMany().HasForeignKey(r => r.ConnectionId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProjectBacklog>(entity =>
        {
            entity.ToTable("project_backlogs");
            entity.HasKey(b => b.Id);
            entity.Property(b => b.Name).HasMaxLength(200).IsRequired();
            entity.Property(b => b.SourceType).HasConversion<string>().HasMaxLength(16);
            entity.Property(b => b.BaseUrl).HasMaxLength(500);
            entity.Property(b => b.ProjectKey).HasMaxLength(100);
            entity.Property(b => b.TokenEnvVar).HasMaxLength(200);
            entity.HasOne<Connection>().WithMany().HasForeignKey(b => b.ConnectionId).OnDelete(DeleteBehavior.Restrict);
            entity.Property(b => b.DefaultWorkflowId);
            entity.HasMany(b => b.Repositories)
                .WithMany()
                .UsingEntity("backlog_repository_links");
            entity.HasMany(b => b.Items)
                .WithOne()
                .HasForeignKey(i => i.BacklogId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasMany(b => b.WorkflowMappings)
                .WithOne()
                .HasForeignKey(m => m.BacklogId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BacklogItem>(entity =>
        {
            entity.ToTable("backlog_items");
            entity.HasKey(i => i.Id);
            entity.Property(i => i.ExternalId).HasMaxLength(200);
            entity.Property(i => i.ItemTypeName).HasMaxLength(100).IsRequired();
            entity.Property(i => i.Title).HasMaxLength(300).IsRequired();
            entity.Property(i => i.Description).HasMaxLength(4000);
            // Internal item state, mapped from the source-specific state
            // (ADR 0023).
            entity.Property(i => i.State).HasConversion<string>().HasMaxLength(16);
            entity.Property(i => i.WorkedBy).HasConversion<string>().HasMaxLength(16).HasDefaultValue(BacklogWorker.Agents);
            entity.Property(i => i.AssignedTo).HasMaxLength(200);
            entity.Ignore(i => i.ParentKey);
            entity.Property(i => i.Phase).HasMaxLength(60);
            entity.Property(i => i.PhaseSeen).HasConversion<string>().HasMaxLength(16);
            entity.Property(i => i.PhaseNote).HasMaxLength(1000);
            // Stable item identity for remote sources: one mirrored row per
            // (backlog, external id); NULL external ids (local items) are
            // distinct in both providers.
            entity.HasIndex(i => new { i.BacklogId, i.ExternalId }).IsUnique();
        });

        modelBuilder.Entity<BacklogProposal>(entity =>
        {
            entity.ToTable("backlog_proposals");
            entity.HasIndex(p => p.RunId).IsUnique();
            entity.HasOne<WorkflowRun>().WithMany().HasForeignKey(p => p.RunId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BacklogChange>(entity =>
        {
            entity.ToTable("backlog_changes");
            entity.Property(c => c.ItemTitle).HasMaxLength(300);
            entity.Property(c => c.By).HasMaxLength(200);
            entity.Property(c => c.What).HasMaxLength(50);
            entity.Property(c => c.Problem).HasMaxLength(1000);
            entity.HasIndex(c => new { c.BacklogId, c.At });
            entity.HasOne<ProjectBacklog>().WithMany().HasForeignKey(c => c.BacklogId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BacklogWorkflowMapping>(entity =>
        {
            entity.ToTable("backlog_workflow_mappings");
            entity.HasKey(m => m.Id);
            entity.Property(m => m.ItemTypeName).HasMaxLength(100).IsRequired();
            entity.HasIndex(m => new { m.BacklogId, m.ItemTypeName }).IsUnique();
            entity.HasOne<WorkflowDefinition>()
                .WithMany()
                .HasForeignKey(m => m.WorkflowId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<TaskItem>(task =>
        {
            task.ToTable("tasks");
            task.HasKey(t => t.Id);
            task.Property(t => t.Title).HasMaxLength(300).IsRequired();
            task.Property(t => t.Description).HasMaxLength(2000);
            task.Property(t => t.BaseBranch).HasMaxLength(200);
            task.Property(t => t.StartedBy).HasMaxLength(40);
            // Lifecycle of the attached task (ADR 0023) and the one-task-per-
            // backlog-item invariant: manual tasks have no item (NULL is
            // distinct in the unique index of both providers).
            task.Property(t => t.State).HasConversion<string>().HasMaxLength(16);
            task.HasIndex(t => t.BacklogItemId).IsUnique();
            task.HasOne(t => t.Workflow)
                .WithMany()
                .HasForeignKey(t => t.WorkflowId)
                .OnDelete(DeleteBehavior.Restrict);
            task.HasOne(t => t.Project)
                .WithMany()
                .HasForeignKey(t => t.ProjectId)
                .OnDelete(DeleteBehavior.Restrict);
            task.HasOne(t => t.BacklogItem)
                .WithMany()
                .HasForeignKey(t => t.BacklogItemId)
                .OnDelete(DeleteBehavior.SetNull);
            task.HasOne<ProjectBacklog>().WithMany().HasForeignKey(t => t.BacklogId).OnDelete(DeleteBehavior.SetNull);
            task.HasMany(t => t.Runs)
                .WithOne()
                .HasForeignKey(r => r.TaskId)
                .OnDelete(DeleteBehavior.Cascade);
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
            entity.Property(q => q.ChoicesJson);
            entity.Property(q => q.ChoiceDetailsJson);
            entity.Property(q => q.Mode).HasConversion<string>().HasMaxLength(16);
            entity.Property(q => q.Answer).HasMaxLength(4000);
            entity.Property(q => q.AnsweredBy).HasMaxLength(200);
            entity.Property(q => q.RecommendedChoice).HasMaxLength(200);
        });

        modelBuilder.Entity<WorkflowRevision>(entity =>
        {
            entity.ToTable("workflow_revisions");
            entity.HasKey(r => new { r.WorkflowId, r.Number });
            entity.Property(r => r.Name).HasMaxLength(200).IsRequired();
            entity.Property(r => r.Description).HasMaxLength(2000);
            entity.Property(r => r.Version).HasMaxLength(40);
            entity.Property(r => r.Yaml).IsRequired();
            entity.Property(r => r.ChangedBy).HasMaxLength(200);
            entity.HasOne<WorkflowDefinition>().WithMany().HasForeignKey(r => r.WorkflowId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<User>(entity =>
        {
            entity.ToTable("users");
            entity.HasKey(u => u.Id);
            entity.Property(u => u.Source).HasMaxLength(16).IsRequired();
            entity.Property(u => u.Subject).HasMaxLength(500).IsRequired();
            entity.Property(u => u.UserName).HasMaxLength(200).IsRequired();
            entity.Property(u => u.DisplayName).HasMaxLength(200);
            entity.Property(u => u.TwoFactorKey).HasMaxLength(1000);
            entity.Property(u => u.EmergencyCodes).HasMaxLength(1000);
            entity.HasIndex(u => new { u.Source, u.Subject }).IsUnique();
        });

        modelBuilder.Entity<UserSession>(entity =>
        {
            entity.ToTable("user_sessions");
            entity.HasKey(s => s.TokenHash);
            entity.Property(s => s.TokenHash).HasMaxLength(64);
            entity.HasOne<User>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Connection>(entity =>
        {
            entity.ToTable("connections");
            entity.Property(c => c.Name).HasMaxLength(200).IsRequired();
            entity.Property(c => c.Kind).HasConversion<string>().HasMaxLength(16);
            entity.Property(c => c.Address).HasMaxLength(500);
            entity.Property(c => c.CredentialEnvVar).HasMaxLength(200);
        });

        modelBuilder.Entity<Responsibility>(entity =>
        {
            entity.ToTable("responsibilities");
            entity.HasKey(r => new { r.ResourceId, r.Duty, r.UserId });
            entity.Property(r => r.Duty).HasConversion<string>().HasMaxLength(16);
            entity.HasOne<User>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AgentAccess>(entity =>
        {
            entity.ToTable("agent_access");
            entity.HasKey(a => a.Harness);
            entity.Property(a => a.Harness).HasMaxLength(32);
            entity.Property(a => a.By).HasConversion<string>().HasMaxLength(16);
            entity.Property(a => a.Model).HasMaxLength(200);
            entity.HasOne<InferenceSystem>().WithMany().HasForeignKey(a => a.InferenceSystemId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<AccessKey>(entity =>
        {
            entity.ToTable("access_keys");
            entity.Property(k => k.Name).HasMaxLength(100);
            entity.Property(k => k.TokenHash).HasMaxLength(64);
            entity.HasIndex(k => k.TokenHash).IsUnique();
            entity.HasOne<User>().WithMany().HasForeignKey(k => k.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ConversationMessage>(entity =>
        {
            entity.ToTable("conversation_messages");
            entity.HasIndex(m => m.UserId);
            entity.HasOne<User>().WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Suggestion>(entity =>
        {
            entity.ToTable("suggestions");
            entity.Property(s => s.Tool).HasMaxLength(64);
            entity.Property(s => s.State).HasConversion<string>().HasMaxLength(16);
            entity.HasIndex(s => s.UserId);
            entity.HasOne<User>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<ConversationMessage>().WithMany().HasForeignKey(s => s.MessageId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<StepTypeVersion>(entity =>
        {
            entity.ToTable("step_types");
            entity.HasKey(v => v.Id);
            entity.Property(v => v.Key).HasMaxLength(40).IsRequired();
            entity.Property(v => v.CreatedBy).HasMaxLength(200);
            entity.HasIndex(v => new { v.Key, v.Number }).IsUnique();
        });

        modelBuilder.Entity<StageType>(entity =>
        {
            entity.ToTable("stage_types");
            entity.HasKey(t => t.Id);
            entity.Property(t => t.Name).HasMaxLength(100).IsRequired();
            entity.HasIndex(t => t.Name).IsUnique();
            entity.Ignore(t => t.Kind);
        });

        modelBuilder.Entity<ProjectStage>(entity =>
        {
            entity.HasOne<StageType>().WithMany().HasForeignKey(s => s.TypeId).OnDelete(DeleteBehavior.Restrict);
            entity.ToTable("project_stages");
            entity.HasOne<Device>().WithMany().HasForeignKey(s => s.DeviceId).OnDelete(DeleteBehavior.Restrict);
            entity.HasKey(s => s.Id);
            entity.Property(s => s.Name).HasMaxLength(100).IsRequired();
            entity.Property(s => s.Kind).HasConversion<string>().HasMaxLength(16);
            entity.Property(s => s.ReachedBy).HasConversion<string>().HasMaxLength(16);
            entity.HasOne<Project>().WithMany().HasForeignKey(s => s.ProjectId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Connection>().WithMany().HasForeignKey(s => s.ConnectionId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(s => new { s.ProjectId, s.Name }).IsUnique();
        });

        modelBuilder.Entity<StageRecord>(entity =>
        {
            entity.ToTable("stage_records");
            entity.HasKey(r => r.Id);
            entity.Property(r => r.Action).HasConversion<string>().HasMaxLength(16);
            entity.Property(r => r.Commit).HasMaxLength(64);
            entity.HasOne<ProjectStage>().WithMany().HasForeignKey(r => r.StageId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RunStep>(entity =>
        {
            entity.ToTable("run_steps");
            entity.HasKey(s => s.Id);
            entity.Property(s => s.NodeId).HasMaxLength(200).IsRequired();
            entity.HasOne<WorkflowRun>().WithMany().HasForeignKey(s => s.RunId).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(s => new { s.RunId, s.NodeId, s.Number }).IsUnique();
        });

        modelBuilder.Entity<ToolUse>(entity =>
        {
            entity.ToTable("tool_uses");
            entity.HasKey(u => u.Id);
            entity.Property(u => u.NodeId).HasMaxLength(200).IsRequired();
            entity.Property(u => u.Tool).HasMaxLength(200).IsRequired();
            entity.Property(u => u.About).HasMaxLength(200);
            entity.Property(u => u.Problem).HasMaxLength(500);
            entity.HasOne<WorkflowRun>().WithMany().HasForeignKey(u => u.RunId).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(u => new { u.RunId, u.At });
        });

        modelBuilder.Entity<RecurringWork>(entity =>
        {
            entity.ToTable("recurring_work");
            entity.Property(w => w.Title).HasMaxLength(200).IsRequired();
            entity.Property(w => w.Description).HasMaxLength(3000).IsRequired();
            entity.Property(w => w.On).HasMaxLength(40).IsRequired();
            entity.Property(w => w.Cron).HasMaxLength(100);
            entity.Property(w => w.Zone).HasMaxLength(100);
            entity.Property(w => w.CheckStep).HasMaxLength(100);
            entity.Property(w => w.CheckWith).HasConversion(
                w => System.Text.Json.JsonSerializer.Serialize(w, (System.Text.Json.JsonSerializerOptions?)null),
                w => System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(w, (System.Text.Json.JsonSerializerOptions?)null)!,
                new Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<Dictionary<string, string>>(
                    (a, b) => a!.Count == b!.Count && !a.Except(b).Any(), w => w.Count, w => new Dictionary<string, string>(w)));
            entity.Property(w => w.UpdatedBy).HasMaxLength(200);
            entity.HasOne<Project>().WithMany().HasForeignKey(w => w.ProjectId).OnDelete(DeleteBehavior.Cascade);
            entity.HasMany(w => w.Turns).WithOne().HasForeignKey(t => t.WorkId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RecurringTurn>(entity =>
        {
            entity.ToTable("recurring_turns");
            entity.Property(t => t.Note).HasMaxLength(1000).IsRequired();
            entity.HasIndex(t => new { t.WorkId, t.RepositoryId }).IsUnique();
        });

        modelBuilder.Entity<HelpRule>(entity =>
        {
            entity.ToTable("help_rules");
            entity.Property(r => r.Key).HasMaxLength(40).IsRequired();
            entity.Property(r => r.Text).HasMaxLength(500).IsRequired();
            entity.Property(r => r.Before).HasMaxLength(500);
            entity.HasIndex(r => new { r.UserId, r.Key }).IsUnique();
            entity.HasOne<User>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Hint>(entity =>
        {
            entity.ToTable("hints");
            entity.Property(h => h.Signal).HasMaxLength(100).IsRequired();
            entity.Property(h => h.Page).HasMaxLength(200).IsRequired();
            entity.Property(h => h.Rule).HasMaxLength(500).IsRequired();
            entity.Property(h => h.Text).HasMaxLength(600).IsRequired();
            entity.Property(h => h.Tool).HasMaxLength(64);
            entity.Property(h => h.Weight).HasConversion<string>().HasMaxLength(16);
            entity.Property(h => h.State).HasConversion<string>().HasMaxLength(16);
            entity.HasIndex(h => h.UserId);
            entity.HasOne<User>().WithMany().HasForeignKey(h => h.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<HelpLook>(entity =>
        {
            entity.ToTable("help_looks");
            entity.HasKey(l => l.UserId);
            entity.Property(l => l.Model).HasMaxLength(200);
            entity.HasOne<User>().WithMany().HasForeignKey(l => l.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<KnownFact>(entity =>
        {
            entity.ToTable("known_facts");
            entity.Property(f => f.Text).HasMaxLength(500).IsRequired();
            entity.Property(f => f.Source).HasMaxLength(300).IsRequired();
            entity.Property(f => f.SavedBy).HasMaxLength(200);
            entity.HasOne<User>().WithMany().HasForeignKey(f => f.UserId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Project>().WithMany().HasForeignKey(f => f.ProjectId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Device>(entity =>
        {
            entity.ToTable("devices");
            entity.Property(d => d.Name).HasMaxLength(100).IsRequired();
            entity.Property(d => d.Kind).HasConversion<string>().HasMaxLength(16);
            entity.Property(d => d.Address).HasMaxLength(500);
            entity.Property(d => d.Access).HasMaxLength(500);
            entity.Property(d => d.SavedBy).HasMaxLength(200);
        });

        modelBuilder.Entity<ReachMark>(entity =>
        {
            entity.ToTable("reach_marks");
            entity.HasKey(m => m.Key);
            entity.Property(m => m.Key).HasMaxLength(100);
        });

        modelBuilder.Entity<ProcessRecord>(entity =>
        {
            entity.ToTable("processes");
            entity.Property(p => p.Title).HasMaxLength(200).IsRequired();
            entity.Property(p => p.Yaml).IsRequired();
            entity.Property(p => p.UpdatedBy).HasMaxLength(200);
            entity.HasOne<Project>().WithMany().HasForeignKey(p => p.ProjectId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EventMark>(entity =>
        {
            entity.ToTable("event_marks");
            entity.HasKey(m => m.Key);
            entity.Property(m => m.Key).HasMaxLength(100);
        });

        modelBuilder.Entity<Runner>(entity =>
        {
            entity.ToTable("runners");
            entity.Property(r => r.Name).HasMaxLength(100).IsRequired();
            entity.Property(r => r.KeyHash).HasMaxLength(64);
            entity.Property(r => r.System).HasMaxLength(16);
            entity.Property(r => r.Version).HasMaxLength(40);
            entity.Property(r => r.Labels).HasMaxLength(1000).HasConversion(
                v => string.Join('\n', v),
                v => v.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList(), Lines);
            entity.HasIndex(r => r.KeyHash).IsUnique();
            entity.HasIndex(r => r.Name).IsUnique();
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

        DatabaseProvider.Adapt(modelBuilder, this.Database.ProviderName);
    }
}
