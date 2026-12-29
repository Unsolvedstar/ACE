using System.Text.Json;
using FluentValidation;

namespace AcmeHR.Application.Workflows;

public class CreateWorkflowRequestValidator : AbstractValidator<CreateWorkflowRequest>
{
    public CreateWorkflowRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Description).MaximumLength(1000);
    }
}

public class UpdateWorkflowRequestValidator : AbstractValidator<UpdateWorkflowRequest>
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public UpdateWorkflowRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Description).MaximumLength(1000);
        RuleFor(x => x.GraphJson).NotEmpty().Must(BeAGraph).WithMessage("This isn't a valid workflow.");
    }

    private static bool BeAGraph(string graphJson)
    {
        try
        {
            var graph = JsonSerializer.Deserialize<WorkflowGraphDto>(graphJson, JsonOptions);

            // The lengths are those of the columns that a run is recorded in.
            return graph is { Nodes: not null, Edges: not null }
                && graph.Nodes.All(n => n is { Id.Length: > 0 and <= 100, Type.Length: > 0 and <= 50, Data: not null })
                && graph.Nodes.DistinctBy(n => n.Id).Count() == graph.Nodes.Count
                && graph.Edges.All(e => e is { Source: not null, Target: not null });
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
