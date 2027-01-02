namespace AgentFlowCode.UnitTests.Architecture;

using ArchUnitNET.Domain;
using ArchUnitNET.Fluent;
using ArchUnitNET.Loader;
using AgentFlowCode.Api;
using AgentFlowCode.Application;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;
using AgentFlowCode.Infrastructure;
using AgentFlowCode.Infrastructure.Persistence;
using Xunit;
using ArchUnitNET.xUnitV3;
using static ArchUnitNET.Fluent.ArchRuleDefinition;

/// <summary>
/// Enforces the 5-layer architecture: Domain &lt;- Application &lt;- Infrastructure
/// and Api, with the Web app depending only on the Api layer (see
/// docs/adr/0001-architecture.md).
/// </summary>
public sealed class LayerArchitectureTests
{
    private static readonly Architecture Architecture = new ArchLoader().LoadAssemblies(
        typeof(TaskItem).Assembly, // Domain
        typeof(WorkflowLoader).Assembly, // Application
        typeof(EfRunPersistence).Assembly, // Infrastructure
        typeof(Startup).Assembly, // Api
        typeof(AgentFlowCode.Web.Components.App).Assembly).Build(); // Web

    [Fact]
    public void Domain_DoesNotDependOnOtherLayers()
    {
        foreach (var other in new[] { NsApplication, NsInfrastructure, NsApi, NsWeb })
        {
            Check(Rule(NsDomain, other));
        }
    }

    [Fact]
    public void Application_DoesNotDependOnInfrastructureApiOrWeb()
    {
        foreach (var other in new[] { NsInfrastructure, NsApi, NsWeb })
        {
            Check(Rule(NsApplication, other));
        }
    }

    [Fact]
    public void Infrastructure_DoesNotDependOnApiOrWeb()
    {
        foreach (var other in new[] { NsApi, NsWeb })
        {
            Check(Rule(NsInfrastructure, other));
        }
    }

    [Fact]
    public void Api_DoesNotDependOnWeb()
    {
        Check(Rule(NsApi, NsWeb));
    }

    [Fact]
    public void Web_DependsOnlyOnApi()
    {
        foreach (var other in new[] { NsDomain, NsApplication, NsInfrastructure })
        {
            Check(Rule(NsWeb, other));
        }
    }

    /// <summary>
    /// Who does the work never sees a connection or a code host: it is given the code,
    /// and will run on other machines (ADR 0058).
    /// </summary>
    [Fact]
    public void Runner_KnowsNoConnectionsAndNoCodeHosts()
    {
        Check(Types().That().Are(typeof(Infrastructure.Agents.CodingAgents), typeof(Infrastructure.Agents.LocalAgentProcesses), typeof(Infrastructure.Agents.RemoteAgentProcesses))
            .Should().NotDependOnAny(Types().That().Are(
                typeof(Application.Stores.IConnectionStore), typeof(Connection), typeof(Application.Credentials), typeof(Infrastructure.Agents.PullRequests))));
    }

    /// <summary>The control asks for a step; who does it, only the distributor knows (ADR 0060).</summary>
    [Fact]
    public void Control_KnowsNoDistributor_AndRunnerAndDistributorShareOnlyWhatTheySay()
    {
        var distributor = Types().That().Are(typeof(Infrastructure.Distribution.Distributor));
        Check(Types().That().ResideInNamespace(NsApplication).Or().ResideInNamespace(@"AgentFlowCode\.Infrastructure\.(Agents|Stages|Persistence)(\..*)?")
            .Should().NotDependOnAny(Types().That().ResideInNamespace(@"AgentFlowCode\.Infrastructure\.Distribution(\..*)?")));
        Check(Types().That().Are(typeof(Infrastructure.Distribution.RunnerService)).Should().NotDependOnAny(distributor));
        Check(Types().That().Are(typeof(Infrastructure.Distribution.Distributor)).Should().NotDependOnAny(Types().That().Are(typeof(Infrastructure.Distribution.RunnerService))));
    }

    /// <summary>A process leads any kind of work; what code needs brings its own rules (ADR 0068).</summary>
    [Fact]
    public void Processes_KnowNothingOfCode()
    {
        Check(Types().That().ResideInNamespace(@"AgentFlowCode\.Application\.Processes(\..*)?").And().AreNot(typeof(Application.Processes.RecurringDesk)) // It works per repository.
            .Should().NotDependOnAny(Types().That().ResideInNamespace(@"AgentFlowCode\.Application\.(Stages|Execution)(\..*)?").Or().Are(typeof(Domain.ProjectRepository), typeof(Domain.ProjectStage), typeof(Domain.StageRecord))));
    }

    private const string NsDomain = @"AgentFlowCode\.Domain(\..*)?";
    private const string NsApplication = @"AgentFlowCode\.Application(\..*)?";
    private const string NsInfrastructure = @"AgentFlowCode\.Infrastructure(\..*)?";
    private const string NsApi = @"AgentFlowCode\.Api(\..*)?";
    private const string NsWeb = @"AgentFlowCode\.Web(\..*)?";

    private static ArchRule<IType> Rule(string layerNamespace, string forbiddenNamespace) =>
        Types().That().ResideInNamespace(layerNamespace)
            .Should().NotDependOnAny(Types().That().ResideInNamespace(forbiddenNamespace));

    private static void Check(ArchRule<IType> rule) =>
        rule.WithoutRequiringPositiveResults().Check(Architecture);
}
