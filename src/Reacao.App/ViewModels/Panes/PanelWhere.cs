using Reacao.App.Localization;
using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.App.ViewModels.Panes;

/// <summary>
/// Onde fica um pano de carga, em palavras ("parede em −X", "cobertura"): nas tabelas do vento e do túnel só o número do
/// pano não dizia ao novato qual face era qual (percurso de 26/12).
/// </summary>
public static class PanelWhere
{
    public static Func<int, string> For(ModelDocument d, Localizer l)
    {
        if (d.LoadPanels.Count == 0)
            return id => "";
        var all = d.LoadPanels.Values.SelectMany(p => p.Outline).ToList();
        var center = (X: all.Average(v => v.X), Y: all.Average(v => v.Y));
        var names = d.LoadPanels.Values.ToDictionary(p => p.Id, p =>
        {
            if (!string.IsNullOrWhiteSpace(p.Name))
                return p.Name!;
            var n = PlaneGeometry.Normal(p.Outline);
            if (Math.Abs(n.Z) > 0.5)
                return l["panel.where.roof"];
            double cx = p.Outline.Average(v => v.X) - center.X, cy = p.Outline.Average(v => v.Y) - center.Y;
            var side = Math.Abs(n.X) >= Math.Abs(n.Y) ? (cx >= 0 ? "+X" : "-X") : (cy >= 0 ? "+Y" : "-Y");
            return l.Format("panel.where.wall", side);
        });
        return id => names.TryGetValue(id, out var s) ? s : "";
    }
}
