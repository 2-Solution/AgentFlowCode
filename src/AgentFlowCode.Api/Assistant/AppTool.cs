namespace AgentFlowCode.Api.Assistant;

using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>Something an AI can do here: one action of the API.</summary>
/// <param name="Title">What it does, for the person who says yes to it.</param>
/// <param name="Route">Path below the API; every {name} is an argument.</param>
/// <param name="Arguments">Name, and JSON type or "id"; a question mark at the end marks one that may be missing.</param>
public sealed record AppTool(
    string Name, string Title, string Description, string Method, string Route, IReadOnlyList<ToolArgument> Arguments, bool Changes)
{
    public JsonElement Schema { get; } = SchemaOf(Arguments);

    /// <summary>The schema of a tool; what is not named in it is refused.</summary>
    public static JsonElement SchemaOf(IReadOnlyList<ToolArgument> arguments)
    {
        var properties = new JsonObject();
        foreach (var argument in arguments)
        {
            var property = new JsonObject { ["type"] = argument.Type == "id" ? "string" : argument.Type, ["description"] = argument.Description };
            if (argument.Type == "id")
            {
                property["format"] = "uuid";
            }

            if (argument.OneOf is { } values)
            {
                property["enum"] = new JsonArray([.. values.Select(v => JsonValue.Create(v))]);
            }

            properties[argument.Name] = property;
        }

        return JsonSerializer.SerializeToElement(new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = new JsonArray([.. arguments.Where(a => !a.IsOptional).Select(a => JsonValue.Create(a.Name))]),
            ["additionalProperties"] = false,
        });
    }
}

/// <param name="Type">"id", "string", "integer" or "boolean".</param>
public sealed record ToolArgument(string Name, string Type, string Description, bool IsOptional = false, IReadOnlyList<string>? OneOf = null);

/// <summary>
/// Everything an AI can do in AgentFlowCode (ADR 0052). The conversation in the
/// app and programs over MCP take the same list. What is missing here on purpose:
/// deleting, users and keys, addresses of stages, repositories and models.
/// </summary>
public static class AppTools
{
    private static readonly ToolArgument Project = new("projectId", "id", "Id of the project.");
    private static readonly ToolArgument Backlog = new("backlogId", "id", "Id of the backlog, from get_project.");
    private static readonly ToolArgument Ticket = new("itemId", "id", "Id of the ticket, from list_tickets.");
    private static readonly ToolArgument TaskId = new("taskId", "id", "Id of the task.");
    private static readonly ToolArgument Run = new("runId", "id", "Id of the run, from get_task.");
    private static readonly ToolArgument Workflow = new("workflowId", "id", "Id of the workflow, from list_workflows.");
    private static readonly ToolArgument Yaml = new("yaml", "string", "The complete workflow as YAML.");

    public const string StartWork = "start_work";
    public const string AnswerQuestion = "answer_question";

    public static IReadOnlyList<AppTool> All { get; } =
    [
        Read("list_projects", "See the projects", "All projects.", "api/projects"),
        Read("get_project", "See a project", "A project with its repositories and backlogs.", "api/projects/{projectId}", Project),
        Read("list_tickets", "See the tickets", "The tickets of a backlog.", "api/projects/{projectId}/backlogs/{backlogId}/items", Project, Backlog),
        Read("list_stages", "See the stages", "Where a project is deployed to, and what was deployed.", "api/projects/{projectId}/stages", Project),
        Read("list_tasks", "See the tasks", "All tasks with the state of their latest run.", "api/tasks"),
        Read("get_task", "See a task", "The latest run of a task: steps, state, open questions.", "api/tasks/{taskId}/runs/latest", TaskId),
        Read("list_workflows", "See the workflows", "All workflows.", "api/workflows"),
        Read("get_workflow", "See a workflow", "A workflow with its YAML and its revision.", "api/workflows/{workflowId}", Workflow),
        new("check_workflow", "Check a workflow", "Checks the YAML of a workflow without saving it. Do this before you save one.", "POST", "api/workflows/validate", [Yaml], false),
        Read("list_models", "See the models", "The inference systems with their models.", "api/inference-systems"),
        Read("list_coding_agents", "See the coding agents", "The coding agents and whether they are signed in.", "api/agents"),

        Change(StartWork, "Start work", "Writes a ticket into the local backlog of a project and starts the workflow that is set for it there.", "POST", "",
            Project, new("title", "string", "Short title, at most 100 characters."), new("description", "string", "What is wanted, complete enough for somebody who did not read this conversation.")),
        Change("create_ticket", "Write a ticket", "Writes a ticket without starting work on it.", "POST", "api/projects/{projectId}/backlogs/{backlogId}/items",
            Project, Backlog, new("title", "string", "Short title."), new("description", "string", "What is wanted.")),
        Change("start_ticket", "Start work on a ticket", "Starts the workflow for a ticket that exists.", "POST", "api/tasks",
            Project, new("backlogItemId", "id", "Id of the ticket."), new("title", "string", "Title of the ticket."), new("description", "string", "Text of the ticket.")),
        Change("set_ticket_state", "Change the state of a ticket", "Changes the state of a ticket.", "PUT", "api/projects/{projectId}/backlogs/{backlogId}/items/{itemId}/state",
            Project, Backlog, Ticket, new("state", "string", "The new state.")),
        Change(AnswerQuestion, "Answer a question", "Answers the open question of a run, only with what the person said.", "POST", "api/tasks/{taskId}/runs/{runId}/questions/{questionId}/answer",
            TaskId, Run, new("questionId", "id", "Id of the question, from get_task."),
            new("choice", "string", "One of the choices, word for word.", true), new("answer", "string", "An answer in own words.", true)),
        Change("resume_run", "Repeat the failed step", "Goes on with a failed run at the step that failed.", "POST", "api/tasks/{taskId}/runs/{runId}/resume", TaskId, Run),
        Change("run_again", "Run a task again", "Starts a new run of a task from the beginning.", "POST", "api/tasks/{taskId}/runs", TaskId),
        Change("create_project", "Create a project", "Creates an empty project.", "POST", "api/projects",
            new("name", "string", "Name."), new("description", "string", "What it is about.")),
        Change("create_workflow", "Create a workflow", "Saves a new workflow.", "POST", "api/workflows",
            new("name", "string", "Name."), new("description", "string", "What it is for."), new("version", "string", "Version, such as 1.0."), Yaml),
        Change("change_workflow", "Change a workflow", "Replaces a workflow; the earlier one stays in its history.", "PUT", "api/workflows/{workflowId}?basedOn={basedOn}",
            Workflow, new("basedOn", "integer", "The revision you read, from get_workflow."),
            new("name", "string", "Name."), new("description", "string", "What it is for."), new("version", "string", "Version."), Yaml),
        Change("use_workflow", "Use a workflow for a project", "Sets the workflow that the work of a project follows.", "PUT", "api/projects/{projectId}/workflow-assignment", Project, Workflow),
    ];

    public static AppTool? Find(string name) => All.FirstOrDefault(t => t.Name == name);

    private static AppTool Read(string name, string title, string description, string route, params ToolArgument[] arguments) =>
        new(name, title, description, "GET", route, arguments, false);

    private static AppTool Change(string name, string title, string description, string method, string route, params ToolArgument[] arguments) =>
        new(name, title, description, method, route, arguments, true);
}
