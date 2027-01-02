namespace AgentFlowCode.Api.Assistant;

using System.Text.Json.Nodes;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Processes;
using AgentFlowCode.Domain;

/// <summary>
/// What is set up: everything a person can change on the pages of the configuration
/// (issue #102). A change names only what becomes different; the rest is read and kept.
/// </summary>
public static class ConfigurationTools
{
    public static readonly IReadOnlyList<string> Areas = ["projects", "backlogs", "stages", "connections", "models", "people", "workflows", "processes"];

    private const string Projects = "api/projects/{projectId}";
    private const string Backlogs = Projects + "/backlogs/{backlogId}";
    private const string None = "00000000-0000-0000-0000-000000000000";

    private static readonly ToolArgument Project = new("projectId", "id", "Id of the project.");
    private static readonly ToolArgument Repository = new("repositoryId", "id", "Id of the repository, from get_project.");
    private static readonly ToolArgument Backlog = new("backlogId", "id", "Id of the backlog, from get_project.");
    private static readonly ToolArgument Ticket = new("itemId", "id", "Id of the ticket, from list_tickets.");
    private static readonly ToolArgument Stage = new("stageId", "id", "Id of the stage, from list_stages.");
    private static readonly ToolArgument StageType = new("stageTypeId", "id", "Id of the stage type, from list_stage_types.");
    private static readonly ToolArgument Connection = new("connectionId", "id", "Id of the connection, from list_connections.");
    private static readonly ToolArgument Runner = new("runnerId", "id", "Id of the runner, from list_runners.");
    private static readonly ToolArgument Model = new("modelId", "id", "Id of the inference server, from list_models.");
    private static readonly ToolArgument User = new("userId", "id", "Id of the person, from list_users.");
    private static readonly ToolArgument Workflow = new("workflowId", "id", "Id of the workflow, from list_workflows.");
    private static readonly ToolArgument Process = new("processId", "id", "Id of the process, from list_processes.");
    private static readonly ToolArgument ProcessFile = new("yaml", "string", "The file, as the templates of list_processes show it, with the rules named there.");
    private static readonly ToolArgument OnlyProject = new("projectId", "id", "Only for this project; without it for all.", true);
    private static readonly ToolArgument Recurring = new("recurringId", "id", "Id of the recurring work, from list_recurring_work.");
    private static readonly ToolArgument Harness = new("harness", "string", "The coding agent.", OneOf: CodingHarness.All);

    private static readonly ToolArgument Device = new("deviceId", "id", "Id of the device, from list_devices.");

    private static readonly ToolArgument[] DeviceFields =
    [
        new("name", "string", "Name."),
        new("kind", "string", "What it is.", OneOf: Enum.GetNames<DeviceKind>()),
        new("address", "string", "Where it answers: a URL, or a host with a port. Without it nobody asks.", true),
        new("access", "string", "How people get to it, never with a password.", true),
        new("connectedWith", "ids", "Other devices it is connected with.", true),
    ];

    private static readonly ToolArgument[] RepositoryFields =
    [
        new("name", "string", "Name."),
        new("sourceType", "string", "Where the code is.", OneOf: Enum.GetNames<RepositorySourceType>()),
        new("location", "string", "Its address, or for LocalGit the folder on the server."),
        new("defaultBranch", "string", "Branch to start from.", true),
        new("connectionId", "id", "The connection to reach it with, from list_connections.", true),
    ];

    private static readonly ToolArgument[] BacklogFields =
    [
        new("name", "string", "Name."),
        new("sourceType", "string", "Where the tickets are. Local: in AgentFlowCode itself.", OneOf: Enum.GetNames<BacklogSourceType>()),
        new("connectionId", "id", "The connection to reach it with; not for Local.", true),
        new("projectKey", "string", "Key, or owner/name, of the project in that system.", true),
        new("repositoryIds", "ids", "The repositories its tickets are about.", true),
        new("writesBack", "boolean", "Whether changes of state go back into that system.", true),
        new("defaultWorkflowId", "id", $"Workflow for tickets without a rule; {None} takes it away.", true),
        new("processId", "id", $"The process its tickets go through, from list_processes; {None} takes it away.", true),
    ];

    private static readonly ToolArgument[] StageFields =
    [
        new("name", "string", "Name."),
        new("order", "integer", "Place in the row, from 1."),
        new("typeId", "id", "Its stage type, from list_stage_types.", true),
        new("reachedBy", "string", "How it is reached.", OneOf: Enum.GetNames<StageReach>()),
        new("connectionId", "id", "The server, for Ssh, Docker and Kubernetes.", true),
        new("target", "string", "Name of the pipeline, for Pipeline.", true),
        new("deployCommand", "string", "Command that deploys, for Ssh, Docker and Kubernetes.", true),
        new("rollbackCommand", "string", "Command that goes back.", true),
        new("deviceId", "id", "The device it is on, from list_devices; then addresses may be paths on it.", true),
        new("address", "string", "URL where the application is.", true),
        new("healthAddress", "string", "URL that says whether it is well.", true),
        new("versionAddress", "string", "URL that names the version.", true),
        new("needsApproval", "boolean", "Whether a person has to agree to a release.", true),
        new("approverIds", "ids", "Who may agree, from list_people; nobody named means everybody.", true),
        new("needsPreviousStage", "boolean", "Whether the same state must have passed the stage before.", true),
    ];

    private static readonly ToolArgument[] RecurringFields =
    [
        new("title", "string", "Title."),
        new("description", "string", "What to do each time; the text of each ticket."),
        new("backlogId", "id", "Where the tickets go; only a Local backlog."),
        new("workflowId", "id", "The workflow that does it, from list_workflows."),
        new("repositoryIds", "ids", "The repositories; without them every one of the project.", true),
        new("on", "string", "What makes it due.", OneOf: RecurringDesk.Triggers),
        new("cron", "string", "For schedule: minute, hour, day, month, weekday.", true),
        new("zone", "string", "Time zone of the schedule, such as Europe/Berlin; else UTC.", true),
        new("checkStep", "string", "Id of a step type that says without AI whether there is work, from list_recurring_work (templates) or list_step_types.", true),
        new("checkWith", "object", "The fields of the check, by name.", true),
        new("isOn", "boolean", "Whether it is switched on."),
    ];

    private static readonly ToolArgument[] ConnectionFields =
    [
        new("name", "string", "Name."),
        new("address", "string", "Its URL; for Ssh user@host, for Docker its host, for Kubernetes context/namespace. Not needed for the public GitHub, GitLab and the like.", true),
        new("credential", "string", "token: a person enters it in a field of its own. variable: the server has it in a variable. Ssh, Docker and Kubernetes know only variable and none.", OneOf: ["token", "variable", "none"]),
        new("credentialVariable", "string", "The NAME of that variable, never the credential.", true),
        new("forAllProjects", "boolean", "Whether every project may use it."),
        new("projectIds", "ids", "Otherwise the projects that may.", true),
        new("readTools", "strings", "Only for Mcp, a tool server: all its tools agents may use that only read.", true),
        new("changeTools", "strings", "Only for Mcp: all its tools that change something and agents may use where a workflow says so.", true),
    ];

    private static readonly ToolArgument[] ModelFields =
    [
        new("name", "string", "Name."),
        new("baseUrl", "string", "Its URL, usually ending in /v1."),
        new("defaultModel", "string", "The model it uses unless a step says otherwise."),
        new("models", "strings", "Further models.", true),
        new("apiKeyEnvVar", "string", "The NAME of the variable of the server that holds the key, never the key.", true),
        new("notes", "string", "What it is for.", true),
        new("isDefault", "boolean", "Whether this conversation and new steps use it."),
    ];

    private static readonly ToolSecret Token = new("token", (arguments, before) =>
    {
        string? Of(string name) => (arguments[name] ?? before?[name])?.ToString();
        var needed = Of("credential") == "token"
            && (before is null || Of("newToken") == "true" || before["credential"]?.ToString() != "token"
                || (arguments["address"] is { } address && address.ToString().TrimEnd('/') != before["address"]?.ToString())); // A stored token never follows to another address by itself.
        return !needed ? null : Of("kind") == "Git" && Of("address")?.StartsWith("ssh:", StringComparison.OrdinalIgnoreCase) == true ? "Private key" : "Token";
    });

    private static readonly System.Text.Json.JsonElement AreaSchema = AppTool.SchemaOf([new("area", "string", "The part of the configuration.", OneOf: Areas)]);

    /// <summary>In two steps, so that not every question carries all actions.</summary>
    internal static ToolFunction Actions() => new("configuration_actions", "Lists what can be changed in one part of the configuration, with the arguments of each action.", AreaSchema, (arguments, _) =>
        Task.FromResult(All.Where(t => t.Area == SuggestionMaker.Text(arguments, "area")).ToList() is { Count: > 0 } found
            ? string.Join('\n', found.Select(t => $"{t.Name}: {t.Title}. {t.Description} Arguments: {t.Schema.GetProperty("properties").GetRawText()} Needed: {t.Schema.GetProperty("required").GetRawText()}"))
            : $"Refused: area is one of {string.Join(", ", Areas)}."));

    public static IReadOnlyList<AppTool> All { get; } =
    [
        // ------------------------------------------------------------ projects
        Set("projects", "change_project", "Change a project", "Name or description.", "PUT", Projects, "project",
            Known(Projects, "name", "description"), [Project, .. Optional(new("name", "string", "Name."), new("description", "string", "What it is about."))]),
        Set("projects", "set_automation", "Change what new tickets start", "What happens to new tickets by themselves.", "PUT", Projects + "/automation-settings", "project",
            Known(Projects, "autoCreateTasks", "requiredItemState", "startMode"), [Project,
            .. Optional(new("autoCreateTasks", "boolean", "Whether new tickets get a task."), new("requiredItemState", "string", "Only tickets in this state.", OneOf: Enum.GetNames<BacklogItemState>()),
                new("startMode", "string", "Automatic starts the work at once.", OneOf: Enum.GetNames<TaskStartMode>()))]),
        Set("projects", "delete_project", "Delete a project", "Only without tasks.", "DELETE", Projects, null, null, Project) with { PersonOnly = true },
        Set("projects", "add_repository", "Connect a repository", "Connects code to a project.", "POST", Projects + "/repositories", "repositories", null, [Project, .. RepositoryFields]) with { PersonOnly = true },
        Set("projects", "change_repository", "Change a repository", "Changes how code is connected.", "PUT", Projects + "/repositories/{repositoryId}", "repositories",
            Listed(Projects, "repositories", "repositoryId", "name", "sourceType", "location", "defaultBranch", "tokenEnvVar", "connectionId"), [Project, Repository, .. Optional(RepositoryFields)]) with { PersonOnly = true },
        Set("projects", "remove_repository", "Remove a repository", "Takes it out of the project; the code stays where it is.", "DELETE", Projects + "/repositories/{repositoryId}", "repositories", null, Project, Repository) with { PersonOnly = true },

        // ------------------------------------------------------------ backlogs
        Set("backlogs", "add_backlog", "Connect a backlog", "Adds an own backlog, or connects one of a tracker.", "POST", Projects + "/backlogs", "backlog", null, [Project, .. BacklogFields]),
        Set("backlogs", "change_backlog", "Change a backlog", "Changes how a backlog is connected.", "PUT", Backlogs, "backlog",
            Listed(Projects, "backlogs", "backlogId", "name", "sourceType", "baseUrl", "projectKey", "tokenEnvVar", "repositoryIds", "defaultWorkflowId", "writesBack", "connectionId"), [Project, Backlog, .. Optional(BacklogFields)]),
        Set("backlogs", "remove_backlog", "Remove a backlog", "Removes a backlog with its tickets here; those of a tracker stay there.", "DELETE", Backlogs, "backlog", null, Project, Backlog) with { PersonOnly = true },
        Set("backlogs", "add_rule", "Set the workflow for a type of ticket", "Tickets of this type follow this workflow.", "POST", Backlogs + "/mappings", "project", null,
            Project, Backlog, new("itemTypeName", "string", "Type of ticket, such as Bug."), Workflow),
        Set("backlogs", "remove_rule", "Remove the rule for a type of ticket", "Tickets of this type follow the default again.", "DELETE", Backlogs + "/mappings/{ruleId}", "project", null,
            Project, Backlog, new("ruleId", "id", "Id of the rule, from list_rules.")) with { PersonOnly = true },
        Set("backlogs", "change_ticket", "Change a ticket", "Changes title, text, type or what it is part of; only in an own backlog.", "PUT", Backlogs + "/items/{itemId}", "backlog",
            Listed(Backlogs + "/items/kept", null, "itemId", "title", "description", "itemTypeName", "parentId"), [Project, Backlog, Ticket,
            .. Optional(new("title", "string", "Title."), new("description", "string", "What is wanted."), new("itemTypeName", "string", "Type, such as Bug."), new("parentId", "id", "The ticket it is part of."))]),
        Set("backlogs", "plan_ticket", "Plan a ticket", "Says when a ticket is done, and by whom.", "PUT", Backlogs + "/items/{itemId}/plan", "backlog",
            Listed(Backlogs + "/items/kept", null, "itemId", "wave", "workedBy", "assignedTo", "workflowId"), [Project, Backlog, Ticket,
            .. Optional(new("wave", "integer", "Which wave, from 1."), new("workedBy", "string", "Agents or a person.", OneOf: Enum.GetNames<BacklogWorker>()), new("assignedTo", "string", "Name of that person."), Workflow)]),
        Set("backlogs", "delete_ticket", "Delete a ticket", "Only without a task.", "DELETE", Backlogs + "/items/{itemId}", "backlog", null, Project, Backlog, Ticket) with { PersonOnly = true },
        Set("backlogs", "start_backlog_run", "Work on a backlog", "Starts a workflow that looks at a whole backlog, such as triage.", "POST", Backlogs + "/runs", "runs", null,
            Project, Backlog, Workflow, new("itemIds", "ids", "Only these tickets; without them all open ones.", true)),

        // -------------------------------------------------------------- stages
        Set("stages", "add_stage", "Add a stage", "Adds a place a project is released to.", "POST", Projects + "/stages", "stages", null, [Project, .. StageFields]) with
        {
            PersonOnly = true, Defaults = new() { ["id"] = None, ["kind"] = "Test", ["needsApproval"] = false, ["approverIds"] = new JsonArray(), ["needsPreviousStage"] = false },
        },
        Set("stages", "change_stage", "Change a stage", "Changes how a stage is reached and what it needs.", "PUT", Projects + "/stages/{stageId}", "stages",
            Listed(Projects + "/stages", "stages", "stageId"), [Project, Stage, .. Optional(StageFields)]) with { PersonOnly = true },
        Set("stages", "delete_stage", "Delete a stage", "What runs there keeps running.", "DELETE", Projects + "/stages/{stageId}", "stages", null, Project, Stage) with { PersonOnly = true },
        Set("stages", "start_release", "Release to a stage", "Releases the code of a project to a stage; its rules still hold.", "POST", Projects + "/stages/{stageId}/releases", "stages", null,
            Project, Stage, new("from", "string", "Branch or commit; without it the branch of the repository.", true)) with { PersonOnly = true },
        Set("stages", "add_stage_type", "Add a stage type", "Types, such as dev, test and production, are the same for all projects.", "POST", "api/stage-types", "stage-types", null,
            new("name", "string", "Name."), new("order", "integer", "Place in the row, from 1."), new("isProduction", "boolean", "Whether real users are there.")) with { PersonOnly = true, Defaults = new() { ["id"] = None } },
        Set("stages", "change_stage_type", "Change a stage type", "For all projects.", "PUT", "api/stage-types/{stageTypeId}", "stage-types", Listed("api/stage-types", "types", "stageTypeId"),
            [StageType, .. Optional(new("name", "string", "Name."), new("order", "integer", "Place in the row."), new("isProduction", "boolean", "Whether real users are there."))]) with { PersonOnly = true },
        Set("stages", "delete_stage_type", "Delete a stage type", "Only when no stage has it.", "DELETE", "api/stage-types/{stageTypeId}", "stage-types", null, StageType) with { PersonOnly = true },

        // --------------------------------------------------------- connections
        Set("connections", "create_connection", "Connect a system", "Connects a code host, a tracker or a server.", "POST", "api/connections", "resources", null,
            [ConnectionFields[0], new("kind", "string", "What it is.", OneOf: Enum.GetNames<ConnectionKind>()), .. ConnectionFields[1..]]) with { PersonOnly = true, Secret = Token },
        Set("connections", "change_connection", "Change a connection", "Changes address, credential or who may use it.", "PUT", "api/connections/{connectionId}", "resources",
            new ToolBase("api/connections", (root, arguments) => Entry(root["connections"], arguments["connectionId"]) is { } found
                ? Only(found, "name", "kind", "address", "credential", "credentialVariable", "forAllProjects", "readTools", "changeTools",
                    ("projectIds", new JsonArray([.. (found["projects"]?.AsArray() ?? []).Select(p => p!["id"]!.DeepClone())])))
                : null),
            [Connection, .. Optional(ConnectionFields), new("newToken", "boolean", "true: the person enters a new token.", true)]) with { PersonOnly = true, Secret = Token },
        Set("connections", "change_runner", "Change a runner", "Its name, its labels, or whether it gets new steps.", "PUT", "api/runners/{runnerId}", "resources",
            Listed("api/runners", null, "runnerId", "name", "labels", "isPaused"), [Runner,
            .. Optional(new("name", "string", "Name."), new("labels", "strings", "What steps may ask for, such as gpu. All of them; its system is always there."), new("isPaused", "boolean", "true: gets no new steps."))]) with { PersonOnly = true },
        Set("connections", "delete_runner", "Remove a runner", "Its steps start again on another one. The program on the machine is no longer let in.", "DELETE", "api/runners/{runnerId}", "resources", null, Runner) with { PersonOnly = true },
        Set("connections", "delete_connection", "Delete a connection", "Only when nothing uses it.", "DELETE", "api/connections/{connectionId}", "resources", null, Connection) with { PersonOnly = true },

        // -------------------------------------------------------------- models
        Set("models", "add_model", "Add an inference server", "Adds a server that answers with models.", "POST", "api/inference-systems", "ai", null, ModelFields) with
            { PersonOnly = true, Defaults = new() { ["type"] = "openai-compatible" } },
        Set("models", "change_model", "Change an inference server", "Changes an inference server.", "PUT", "api/inference-systems/{modelId}", "ai",
            Listed("api/inference-systems", null, "modelId"), [Model, .. Optional(ModelFields)]) with { PersonOnly = true },
        Set("models", "delete_model", "Delete an inference server", "Steps that name it stop working.", "DELETE", "api/inference-systems/{modelId}", "ai", null, Model) with { PersonOnly = true },
        Set("models", "set_agent_access", "Choose how a coding agent reaches its model", "By a subscription, an API key of the server, or an inference server.", "PUT", "api/agents/{harness}/access", "ai", null,
            Harness, new("access", "string", "The way.", OneOf: ["subscription", "apiKey", "endpoint"]), new("endpointId", "id", "The inference server, for endpoint.", true), new("model", "string", "A model other than the usual one.", true)) with { PersonOnly = true },
        Set("models", "clear_agent_access", "Take back how a coding agent reaches its model", "A sign-in stays where it is.", "DELETE", "api/agents/{harness}/access", "ai", null, Harness) with { PersonOnly = true },

        // -------------------------------------------------------------- people
        Set("people", "create_user", "Add a person", "Somebody who may sign in. The person who agrees enters the first password.", "POST", "api/users", "users", null,
            new("userName", "string", "Name to sign in with."), new("displayName", "string", "Full name."), new("isAdmin", "boolean", "Whether they administer AgentFlowCode.")) with
            { PersonOnly = true, Secret = new("password", (_, _) => "Password") },
        Set("people", "change_user", "Change a person", "Name, role, whether they may sign in, or a new password.", "PUT", "api/users/{userId}", "users",
            Listed("api/users", null, "userId", "displayName", "isAdmin", "isDisabled", "mayWriteSteps") with { Body = (_, changed) => changed }, [User,
            .. Optional(new("displayName", "string", "Full name."), new("isAdmin", "boolean", "Whether they administer AgentFlowCode."), new("isDisabled", "boolean", "true: may not sign in any more."),
                new("mayWriteSteps", "boolean", "Whether they may make step types, whose programs run on the runners."),
                new("withoutTwoFactor", "boolean", "true: signs in without an authenticator app again, for somebody who lost the device."),
                new("newPasswordWanted", "boolean", "true: the person who agrees enters a new password."))]) with
            { PersonOnly = true, Secret = new("newPassword", (arguments, _) => arguments["newPasswordWanted"]?.ToString() == "true" ? "New password" : null) },
        Set("people", "change_own_name", "Change your name", "The name others see of the person you talk to.", "PUT", "api/auth/me", "account", Known("api/auth/me", "displayName"),
            new ToolArgument("displayName", "string", "Full name.")) with { PersonOnly = true },
        Set("people", "set_responsible", "Say who is responsible", "Who acts for a connection or an inference server.", "PUT", "api/responsibilities/{resourceId}", "resources",
            new ToolBase("api/responsibilities", (root, arguments) => Duties(root, arguments)) { Body = DutyList },
            new("resourceId", "id", "Id of the connection or inference server."), new("duty", "string", "Outage: when it is down. Access: credentials. Use: who may use it.", OneOf: Enum.GetNames<Duty>()),
            new("userIds", "ids", "Who, from list_people.")) with { PersonOnly = true },

        // ----------------------------------------------------------- workflows
        Set("workflows", "restore_workflow", "Go back to an earlier workflow", "Makes an earlier revision the current one.", "POST", "api/workflows/{workflowId}/revisions/{number}/restore", "workflow", null,
            Workflow, new("number", "integer", "The revision.")),
        Set("workflows", "save_step_type", "Save a step type", "Saves a step type people can use in workflows, as a new version. Its program runs on the runners.", "PUT", "api/step-types/{key}", "step-types", null,
            new("key", "string", "Its id: small letters, digits and hyphens."), new("basedOn", "integer", "The newest version you read, from list_step_types; 0 for a new type."), new("projectId", "id", "Only for this project; without it for all.", true),
            new("yaml", "string", "The file: kind: Step, id, title, description, icon (M… path data, 18 by 18), inputs (name, label, type text|number|yesNo|choice, default, required, choices), results (name, type text|number|yesNo), "
                + "and either script (sh, or a first line #!; gets INPUT_NAME, writes name=value lines into the file $STEP_RESULTS) or duties (what an agent does). "
                + "With a script also: ask (what a model is asked about the output of the script; it answers with the results), after (a script that then gets RESULT_NAME), keys (names of variables of the runner, all STEP_…), "
                + "changesFiles, timeoutMinutes, needs (labels of the runner).")) with { PersonOnly = true },
        Set("workflows", "delete_step_type", "Delete a step type", "Only when no workflow uses it.", "DELETE", "api/step-types/{key}", "step-types", null, new ToolArgument("key", "string", "Its id.")) with { PersonOnly = true },
        Set("workflows", "delete_workflow", "Delete a workflow", "Runs of it keep their copy.", "DELETE", "api/workflows/{workflowId}", null, null, Workflow) with { PersonOnly = true },

        Set("models", "allow_agent_host", "Let agents reach a host", "Adds it to the list of hosts the agents reach, such as that of an inference server.", "POST", "api/agent-hosts", "ai", null, new ToolArgument("address", "string", "Address with http or https, host and port.")) with { PersonOnly = true },

        Set("models", "forbid_agent_host", "Take a host away from the agents", "Removes an address from the hosts somebody allowed them.", "DELETE", "api/agent-hosts?address={address}", "ai", null, new ToolArgument("address", "string", "The address, as it was allowed.")) with { PersonOnly = true },

        // ------------------------------------------------------------ devices
        Set("connections", "add_device", "Write down a device", "A server, computer, phone or service that is there, also when nothing is set up with it.", "POST", "api/devices", "resources", null, DeviceFields) with { PersonOnly = true },
        Set("connections", "change_device", "Change a device", "Name, kind, address, how to get to it, and what it is connected with.", "PUT", "api/devices/{deviceId}", "resources",
            Listed("api/devices", null, "deviceId", [.. DeviceFields.Select(f => f.Name)]), [Device, .. Optional(DeviceFields)]) with { PersonOnly = true },
        Set("connections", "delete_device", "Remove a device", "Only from the list; the thing itself stays as it is.", "DELETE", "api/devices/{deviceId}", "resources", null, Device) with { PersonOnly = true },

        // ------------------------------------------------------------ processes
        Set("processes", "add_process", "Add a process", "The way tickets take: states, rules, who works where. Begin with a template from list_processes.", "POST", "api/processes", "processes", null, ProcessFile, OnlyProject),
        Set("processes", "change_process", "Change a process", "Saves a process anew. Tickets stay where they are.", "PUT", "api/processes/{processId}", "processes",
            Listed("api/processes", "processes", "processId", "yaml", "projectId", "revision"), [Process, .. Optional(ProcessFile, OnlyProject)]),
        Set("processes", "delete_process", "Delete a process", "Only when no backlog uses it.", "DELETE", "api/processes/{processId}", "processes", null, Process) with { PersonOnly = true },
        Set("processes", "add_recurring_work", "Add recurring work", "Work that comes again and again: each time it is due, each repository gets a ticket, unless a check finds nothing to do.", "POST", Projects + "/recurring", "recurring", null, [Project, .. RecurringFields]),
        Set("processes", "change_recurring_work", "Change recurring work", "What, when, where, or switched off.", "PUT", Projects + "/recurring/{recurringId}", "recurring",
            Listed(Projects + "/recurring", "work", "recurringId", [.. RecurringFields.Select(f => f.Name)]), [Project, Recurring, .. Optional(RecurringFields)]),
        Set("processes", "delete_recurring_work", "Delete recurring work", "Its tickets stay.", "DELETE", Projects + "/recurring/{recurringId}", "recurring", null, Project, Recurring) with { PersonOnly = true },
    ];

    private static AppTool Set(
        string area, string name, string title, string description, string method, string route, string? shows, ToolBase? before, params ToolArgument[] arguments) =>
        new(name, title, description, method, route, arguments, true) { Area = area, Shows = shows, Before = before };

    private static ToolArgument[] Optional(params ToolArgument[] arguments) => [.. arguments.Select(a => a with { IsOptional = true })];

    /// <summary>The thing itself is what the address answers.</summary>
    private static ToolBase Known(string route, params string[] fields) => new(route, (root, _) => Only(root.AsObject(), [.. fields.Select(f => (Field)f)]));

    /// <summary>The thing is one of a list; without fields all of it is sent back.</summary>
    private static ToolBase Listed(string route, string? list, string id, params string[] fields) => new(route, (root, arguments) =>
        Entry(list is null ? root : root[list], arguments[id]) is { } found ? fields.Length == 0 ? found.DeepClone().AsObject() : Only(found, [.. fields.Select(f => (Field)f)]) : null);

    private static JsonObject? Entry(JsonNode? list, JsonNode? id) =>
        (list as JsonArray)?.FirstOrDefault(e => string.Equals(e?["id"]?.ToString(), id?.ToString(), StringComparison.OrdinalIgnoreCase))?.AsObject();

    private static JsonObject Only(JsonObject from, params Field[] fields) =>
        new(fields.Select(f => KeyValuePair.Create(f.Name, f.Value ?? from[f.Name]?.DeepClone())));

    private static JsonObject Duties(JsonNode root, JsonObject arguments)
    {
        var all = (root["responsibilities"]?.AsArray() ?? []).Where(r => string.Equals(r?["resourceId"]?.ToString(), arguments["resourceId"]?.ToString(), StringComparison.OrdinalIgnoreCase)).ToLookup(r => r!["duty"]!.ToString() == arguments["duty"]?.ToString());
        return new JsonObject
        {
            ["duty"] = arguments["duty"]?.DeepClone(),
            ["userIds"] = new JsonArray([.. all[true].Select(r => r!["userId"]!.DeepClone())]),
            ["others"] = new JsonArray([.. all[false].Select(r => r!.DeepClone())]),
        };
    }

    private static JsonNode DutyList(JsonObject before, JsonObject arguments) => new JsonArray(
    [
        .. before["others"]!.AsArray().Select(r => r!.DeepClone()),
        .. arguments["userIds"]!.AsArray().Select(u => new JsonObject { ["resourceId"] = None, ["duty"] = arguments["duty"]!.DeepClone(), ["userId"] = u!.DeepClone() }),
    ]);

    private readonly record struct Field(string Name, JsonNode? Value = null)
    {
        public static implicit operator Field(string name) => new(name);

        public static implicit operator Field((string Name, JsonNode Value) field) => new(field.Name, field.Value);
    }
}
