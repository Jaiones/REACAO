namespace Reacao.App.Commands;

// Atalhos de uma tecla para as ferramentas (5.4i), num arquivo só para não espalhar por todas as abas. As letras seguem
// o nome em português; P fica livre para a perspectiva da vista 3D e Shift marca as cargas.
public static partial class BuiltInCommands
{
    public static readonly IReadOnlyDictionary<string, string> ToolShortcuts = new Dictionary<string, string>
    {
        ["model.node"] = "N",
        ["model.member"] = "B",
        ["model.support"] = "A",
        ["model.slab"] = "L",
        ["loads.panel"] = "Shift+P",
        ["loads.nodal"] = "Shift+N",
        ["loads.member"] = "Shift+B",
        ["loads.surface"] = "Shift+L",
        ["edit.move"] = "M",
        ["edit.copy"] = "C",
        ["edit.mirror"] = "E",
        ["edit.array"] = "R",
        ["edit.measure"] = "D",
        ["view.new"] = "X",
    };

    private static void Shortcuts(CommandRegistry r)
    {
        foreach (var (id, gesture) in ToolShortcuts)
        {
            if (r.TryGet(id, out var c) && c.Gesture is null)
                r.Replace(c with { Gesture = gesture });
        }
    }
}
