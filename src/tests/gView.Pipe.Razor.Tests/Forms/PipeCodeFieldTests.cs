using gView.Pipe.Razor.Forms;
using Microsoft.JSInterop;
using MudBlazor.Services;

namespace gView.Pipe.Razor.Tests.Forms;

/// <summary>
/// The Monaco editor of code fields: an editor that Monaco hasn't created in the browser (removed again right away, Monaco
/// not loaded) must not end the circuit, which froze the whole editor UI.
/// </summary>
public class PipeCodeFieldTests : BunitContext
{
    public PipeCodeFieldTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
    }

    [Fact]
    public void An_editor_that_does_not_start_shows_a_message_instead_of_failing()
    {
        // what BlazorMonaco's OnAfterRenderAsync runs into when the editor isn't there in the browser
        JSInterop.SetupVoid("blazorMonaco.editor.setEventListener", _ => true)
            .SetException(new JSException("Couldn't find the editor with id: gview-pipe-code-x editors.length: 0"));

        var field = Render<PipeCodeField>(ps => ps.Add(p => p.Label, "Where").Add(p => p.Value, "a = 1"));

        field.WaitForAssertion(() => Assert.Contains("The editor didn't start", field.Markup));
        Assert.Contains("Where", field.Markup);
    }

    [Fact]
    public void Reload_starts_a_new_editor()
    {
        // the first editor fails, the reloaded one starts
        var fail = true;
        JSInterop.SetupVoid("blazorMonaco.editor.setEventListener", _ => fail)
            .SetException(new JSException("Couldn't find the editor"));
        var field = Render<PipeCodeField>(ps => ps.Add(p => p.Value, "a = 1"));
        field.WaitForAssertion(() => Assert.Contains("The editor didn't start", field.Markup));
        var failedEditor = CreatedEditorIds().Last();

        fail = false;
        field.Find(".gview-pipe-code-field-failed button").Click();

        field.WaitForAssertion(() => Assert.DoesNotContain("The editor didn't start", field.Markup));
        Assert.NotEqual(failedEditor, CreatedEditorIds().Last());
    }

    [Fact]
    public void A_new_value_is_not_sent_to_an_editor_that_did_not_start()
    {
        JSInterop.SetupVoid("blazorMonaco.editor.create", _ => true).SetException(new JSException("monaco is not defined"));
        var field = Render<PipeCodeField>(ps => ps.Add(p => p.Value, "a = 1"));
        field.WaitForAssertion(() => Assert.Contains("The editor didn't start", field.Markup));

        field.Render(ps => ps.Add(p => p.Value, "b = 2"));

        Assert.DoesNotContain(JSInterop.Invocations, i => i.Identifier == "blazorMonaco.editor.setValue");
    }

    private List<string> CreatedEditorIds()
        => JSInterop.Invocations.Where(i => i.Identifier == "blazorMonaco.editor.create").Select(i => i.Arguments[0]?.ToString() ?? "").ToList();
}
