using AnythinkMcp.Ui;
using FluentAssertions;
using ModelContextProtocol.Protocol;

namespace AnythinkMcp.Tests;

public class HostedModeMetaTests
{
    private static CallToolResult Ok(string text, bool error = false) =>
        new() { Content = [new TextContentBlock { Text = text }], IsError = error };

    [Fact]
    public void CreatedId_WorkflowCreate_IsInMeta() =>
        McpUiRoutes.CreatedId("workflows_create", Ok("✓ Workflow Restock created (id: 42).")).Should().Be("42");

    [Fact]
    public void CreatedId_StepAdd_IsTheStepId() =>
        McpUiRoutes.CreatedId("workflows_step_add", Ok("✓ Step notify (id: 7) added to workflow 42.")).Should().Be("7");

    [Fact]
    public void CreatedId_WorkflowCreateWithSteps_IsTheWorkflowId() =>
        McpUiRoutes.CreatedId("workflows_create", Ok("Workflow W created (id: 42).\nStep a (id: 7) added.")).Should().Be("42");

    [Fact]
    public void CreatedId_ErrorResult_IsAbsent() =>
        McpUiRoutes.CreatedId("data_create", Ok("failed (id: 9)", error: true)).Should().BeNull();

    [Fact]
    public void CreatedId_ReadTool_IsAbsent() =>
        McpUiRoutes.CreatedId("data_list", Ok("Record (id: 9)")).Should().BeNull();

    [Fact]
    public void CreatedId_UnmappedTool_IsAbsent() =>
        McpUiRoutes.CreatedId("secrets_create", Ok("Secret created (id: 9)")).Should().BeNull();

    [Fact]
    public void CreatedId_NoIdInText_IsAbsent() =>
        McpUiRoutes.CreatedId("data_create", Ok("done")).Should().BeNull();
}
