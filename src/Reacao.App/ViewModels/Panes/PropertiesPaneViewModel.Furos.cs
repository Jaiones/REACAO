using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>
/// Furos na alma no inspetor da barra (formato 47, ADR 0271), uma barra por vez: acrescentar, editar posição, forma,
/// medidas, excentricidade e, no aço, as barras de reforço, e tirar. A conferência das medidas é a do registro (<see cref="MemberWebOpening.Problem"/>).
/// O furo não muda a análise; fora do alcance da verificação, a barra fica com FURO_NA_ALMA_NAO_VERIFICADO.
/// </summary>
public sealed partial class PropertiesPaneViewModel
{
    private static EditCommand SetWebOpenings(int member, IReadOnlyList<MemberWebOpening> openings) => new("edit.setWebOpenings",
        d => d with { Members = d.Members.SetItem(member, d.Members[member].WithWebOpenings(openings)) }, member);

    private void AddWebOpeningFields(Member m, double length)
    {
        var c = _l.Culture;
        var id = m.Id;
        var list = m.WebOpenings;
        // Só barra de pórtico (viga, pilar) ou que já tem furo: diagonais, tirantes e treliças não ganham o grupo.
        if (list.Count == 0 && MemberKinds.KindOf(m) != MemberKind.Frame)
            return;
        Fields.Add(new HeaderField(_l.Format("webOpening.header", list.Count)));
        if (list.Count > 0)
            Fields.Add(new ReadOnlyField("", _l[IsConcrete(m) ? "webOpening.concrete" : m.Material.Kind == MaterialKind.Steel ? "webOpening.steel" : "webOpening.notChecked"]));

        // Grava a lista com o furo i trocado, se o registro aceitar as medidas; senão devolve o problema.
        string? Replace(int i, MemberWebOpening o)
        {
            if (o.Problem(length, m.Section.Bounds) is { } problem)
                return problem;
            var next = list.ToList();
            next[i] = o;
            return Run(SetWebOpenings(id, next)) ? null : _l["properties.error.number"];
        }

        string Mm(double v) => (v * 1000).ToString("0.#", c);
        for (var i = 0; i < list.Count; i++)
        {
            var index = i;
            var o = list[i];
            Fields.Add(new ActionField(_l.Format("webOpening.item", i + 1),
                o.Shape == WebOpeningShape.Circle ? _l.Format("webOpening.circle", Mm(o.Width)) : _l.Format("webOpening.rect", Mm(o.Width), Mm(o.Height)),
                _l["webOpening.remove"], () => Run(SetWebOpenings(id, [.. list.Where((_, k) => k != index)]))));
            Fields.Add(new TextField(_l["webOpening.position"], o.Position.ToString("0.###", c), "", text =>
                Number(text, out var v) ?? Replace(index, o with { Position = v }), "m"));
            Fields.Add(new ChoiceField(_l["webOpening.shape"],
                [new(_l["webOpening.shape.Circle"], WebOpeningShape.Circle), new(_l["webOpening.shape.Rectangle"], WebOpeningShape.Rectangle)],
                o.Shape, v =>
                {
                    var shape = (WebOpeningShape)v;
                    if (shape != o.Shape) // redondo = largura e altura iguais, sem raio
                        Replace(index, shape == WebOpeningShape.Circle ? o with { Shape = shape, Height = o.Width, CornerRadius = 0 } : o with { Shape = shape });
                }));
            Fields.Add(new TextField(_l[o.Shape == WebOpeningShape.Circle ? "webOpening.diameter" : "webOpening.width"], Mm(o.Width), "", text =>
                Number(text, out var v) ?? Replace(index, o.Shape == WebOpeningShape.Circle ? o with { Width = v / 1000, Height = v / 1000 } : o with { Width = v / 1000 }), "mm"));
            if (o.Shape == WebOpeningShape.Rectangle)
            {
                Fields.Add(new TextField(_l["webOpening.height"], Mm(o.Height), "", text => Number(text, out var v) ?? Replace(index, o with { Height = v / 1000 }), "mm"));
                Fields.Add(new TextField(_l["webOpening.corner"], Mm(o.CornerRadius), "", text => Number(text, out var v) ?? Replace(index, o with { CornerRadius = v / 1000 }), "mm"));
            }

            Fields.Add(new TextField(_l["webOpening.offset"], Mm(o.Offset), "", text => Number(text, out var v) ?? Replace(index, o with { Offset = v / 1000 }), "mm"));
            if (m.Material.Kind == MaterialKind.Steel || o.Reinforcement is not null)
                AddBars(index, o);
        }

        // Barras chatas soldadas na alma acima e abaixo do furo.
        void AddBars(int index, MemberWebOpening o)
        {
            const string None = "None", One = "One", Both = "Both";
            Fields.Add(new ChoiceField(_l["webOpening.bars"], [.. new[] { None, One, Both }.Select(k => new Choice<object>(_l["webOpening.bars." + k], k))],
                o.Reinforcement is null ? None : o.Reinforcement.BothSides ? Both : One, v =>
                {
                    // Novo: barras de 50 x 8 mm que passam um quarto do furo (15 cm ou mais) de cada borda.
                    var bars = o.Reinforcement ?? new WebOpeningReinforcement(0.05, 0.008, Math.Max(0.15, Math.Ceiling(o.Width / 4 * 100) / 100), true);
                    var next = o with { Reinforcement = v is None ? null : bars with { BothSides = v is Both } };
                    if (next != o)
                        Replace(index, next);
                }));
            if (o.Reinforcement is not { } r)
                return;
            void Size(string key, double value, Func<double, WebOpeningReinforcement> with) =>
                Fields.Add(new TextField(_l[key], Mm(value), "", text => Number(text, out var v) ?? Replace(index, o with { Reinforcement = with(v / 1000) }), "mm"));
            Size("webOpening.bars.width", r.Width, v => r with { Width = v });
            Size("webOpening.bars.thickness", r.Thickness, v => r with { Thickness = v });
            Size("webOpening.bars.extension", r.Extension, v => r with { Extension = v });
        }

        Fields.Add(new ActionField("", "", _l["webOpening.add"], () =>
        {
            if (NewOpening(m, length) is { } o)
                Run(SetWebOpenings(id, [.. list, o]));
        }));
    }

    private static bool IsConcrete(Member m) => m.Material.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete;

    /// <summary>
    /// Novo furo: redondo, no meio do vão livre de outro furo, com até um terço da altura da seção (no concreto, também até
    /// 12 cm, a medida da condição b da NBR 6118, 13.2.5.1), arredondado para baixo ao centímetro; 100 mm sem as cotas.
    /// Nulo se não couber.
    /// </summary>
    private static MemberWebOpening? NewOpening(Member m, double length)
    {
        var h = m.Section.Bounds is { } b ? b.ZMax - b.ZMin : 0.3;
        var d = Math.Max(0.02, Math.Floor(Math.Min(h / 3, IsConcrete(m) ? 0.12 : double.PositiveInfinity) / 0.01 + 1e-9) * 0.01);
        var x = Enumerable.Range(1, 9).Select(k => length * k / 10).Prepend(length / 2)
            .FirstOrDefault(p => m.WebOpenings.All(q => Math.Abs(q.Position - p) > (q.Width + d) / 2 + 0.05), length / 2);
        var o = new MemberWebOpening(Math.Round(x, 3), 0, d, d, WebOpeningShape.Circle);
        return o.Problem(length, m.Section.Bounds) is null ? o : null;
    }

    /// <summary>Várias barras de pórtico selecionadas: um furo novo em cada uma, num passo só do desfazer.</summary>
    private void AddWebOpeningBatch(IReadOnlyList<Member> members)
    {
        var frames = members.Where(m => MemberKinds.KindOf(m) == MemberKind.Frame).ToList();
        if (frames.Count < 2)
            return;
        Fields.Add(new HeaderField(_l.Format("webOpening.header", frames.Sum(m => m.WebOpenings.Count))));
        Fields.Add(new ActionField("", _l.Format("webOpening.batch", frames.Count), _l["webOpening.add"], () =>
        {
            var changes = frames.Select(m =>
            {
                var a = _document.Nodes.GetValueOrDefault(m.Start.Id) ?? m.Start;
                var b = _document.Nodes.GetValueOrDefault(m.End.Id) ?? m.End;
                return (m, o: NewOpening(m, Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2) + Math.Pow(b.Z - a.Z, 2))));
            }).Where(t => t.o is not null).ToList();
            if (changes.Count == 0)
                return;
            Run(new EditCommand("edit.setWebOpenings", d => d with
            {
                Members = d.Members.SetItems(changes.Select(t => KeyValuePair.Create(t.m.Id, d.Members[t.m.Id].WithWebOpenings([.. d.Members[t.m.Id].WebOpenings, t.o!])))),
            }, changes[0].m.Id));
        }));
    }
}
