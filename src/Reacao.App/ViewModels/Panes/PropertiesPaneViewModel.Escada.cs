using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;

namespace Reacao.App.ViewModels.Panes;

public sealed partial class PropertiesPaneViewModel
{
    /// <summary>Escadas: medidas, cargas e bitola (em lote) e, com uma só, quem recebe as reações e o dimensionamento.</summary>
    private void AddStairFields()
    {
        var ids = _selection.Stairs;
        var stairs = _document.Stairs.Where(s => ids.Contains(s.Id)).ToList();
        if (_selection.Count > ids.Count)
            Fields.Add(new HeaderField(_l.Format("properties.header.stairs", ids.Count)));
        string N(double v, string f = "0.##") => v.ToString(f, _l.Culture);

        void Measure(string key, Func<StairRun, double> get, Func<StairRun, double, StairRun> set) =>
            Fields.Add(new TextField(_l[key], Common(stairs, s => N(get(s))) ?? "", Many, text => Number(text, out var v) ?? Change(s => set(s, v))));

        // A medida que não serve (patamar maior que o vão, por exemplo) volta ao valor anterior com o motivo.
        string? Change(Func<StairRun, StairRun> change)
        {
            if (stairs.Select(change).SelectMany(s => s.Validate()).FirstOrDefault() is { } error)
                return error;
            return Run(StairEdits.Change(ids, change)) ? null : _l["properties.error.number"];
        }

        if (stairs is [var one])
        {
            Fields.Add(new TextField(_l["properties.stair.name"], one.Name, "", text => Change(s => s with { Name = text.Trim() })));
            Fields.Add(new ReadOnlyField(_l["properties.stair.step"],
                _l.Format("properties.stair.stepValue", N(one.Riser * 100, "0.0"), N(one.Tread * 100, "0.0"), N((one.Tread + 2 * one.Riser) * 100, "0.0"))));
            if (StairStepText.Warning(_l, one) is { } warning)
                Fields.Add(new WarningField(warning));
        }
        else if (stairs.Where(s => !StairStep.Ok(s.Riser, s.Tread)).Select(s => s.Id).ToList() is { Count: > 0 } off)
        {
            Fields.Add(new WarningField(_l.Format("stairStep.many", string.Join(", ", off))));
        }

        Measure("properties.stair.risers", s => s.Risers, (s, v) => s with { Risers = (int)Math.Round(v) });
        Measure("stairTool.width", s => s.Width, (s, v) => s with { Width = v });
        Measure("stairTool.thickness", s => s.Thickness * 100, (s, v) => s with { Thickness = v / 100 });
        Measure("properties.stair.start", s => s.StartLanding, (s, v) => s with { StartLanding = v });
        Measure("properties.stair.end", s => s.EndLanding, (s, v) => s with { EndLanding = v });
        Measure("stairTool.finish", s => s.Finish, (s, v) => s with { Finish = v });
        Measure("stairTool.live", s => s.Live, (s, v) => s with { Live = v });
        Measure("properties.stair.fck", s => s.Fck, (s, v) => s with { Fck = v });
        Measure("properties.stair.bar", s => s.BarDiameter * 1000, (s, v) => s with { BarDiameter = v / 1000 });

        if (stairs is not [var stair])
            return;
        Fields.Add(new ChoiceField(_l["stairTool.liveCase"], StairEdits.LiveCases(_document).Select(c => new Choice<object>(c.Name, c.Name)), StairEdits.CaseOf(_document, stair.Id, true),
            v => Run(StairEdits.Set(stair, StairEdits.CaseOf(_document, stair.Id, false) ?? StairEdits.DeadCase, (string)v))));
        var ends = StairEdits.Ends(_document, stair);
        foreach (var (end, key) in new[] { (ends[0], "properties.stair.below"), (ends[1], "properties.stair.above") })
        {
            var on = string.Join(", ", end.Beams.Select(b => _l.Format("concreteModule.stair.launch.beam", b)).Concat(end.Slabs.Select(p => _l.Format("concreteModule.stair.launch.slab", p))));
            if (stair.OnGround && end == ends[0])
                on = _l["concreteModule.stair.launch.ground"];
            var text = _l.Format("properties.stair.reaction", N(end.Dead), N(end.Live), on.Length > 0 ? on : _l["properties.stair.nothing"]);
            if (on.Length > 0 && end.Missing > 0)
                text += ". " + _l.Format("concreteModule.stair.launch.missing", N(end.Missing));
            Fields.Add(new ReadOnlyField(_l[key], text));
        }

        var check = StairChecks.Check(stair);
        Fields.Add(new ReadOnlyField(_l["properties.stair.check"], check is { Flight: { } f, Service: { } e }
            ? _l.Format("properties.stair.checkValue", N(f.Main.As * 1e4), N(f.Distribution * 1e4), N(e.Deflection * 1000, "0.0"), N(e.DeflectionLimit * 1000, "0.0"),
                _l[check.Ok && StairDetail.Of(check, _document.Members.Values, _document.Plates.Values) is { Anchored: true } ? "properties.stair.checkOk" : "properties.stair.checkFails"])
            : check.Error ?? ""));
    }
}
