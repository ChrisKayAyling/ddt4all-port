using Ddt4All.App.ViewModels;
using Ddt4All.Core.Ecu;

namespace Ddt4All.App.Tests;

public class AdaptationsGraphsTests
{
    [Theory]
    [InlineData("Reset adaptations", 3)]
    [InlineData("RAZ des apprentissages", 3)]
    [InlineData("Remise à zéro des adaptatifs", 3)]
    [InlineData("Learned values reset", 3)]
    [InlineData("Reset", 1)]
    [InlineData("Injector correction", 2)]
    [InlineData("Lambda sensor heater test", 0)]
    public void Score_ranks_reset_like_names(string name, int expected) => Assert.Equal(expected, AdaptationsViewModel.Score(name));

    [Fact]
    public void Strip_removes_accents() => Assert.Equal("reinitialisation", AdaptationsViewModel.Strip("Réinitialisation"));

    /// <summary>Survey of the real ecu.zip: how many ECUs expose an adaptation-reset-looking request, and what do they look like.</summary>
    [Fact]
    public void Real_zip_survey()
    {
        RealZip.RequireOrSkip();
        var db = RealZip.Db();
        int ecus = 0, withLikely = 0, errors = 0;
        var names = new Dictionary<string, int>();
        foreach (var e in db.Entries)
        {
            EcuFile f;
            try { f = db.LoadEcu(e); } catch { errors++; continue; }
            ecus++;
            var c = AdaptationsViewModel.FindCandidates(f, new List<EcuRequest>()).Where(x => x.IsLikely).ToList();
            if (c.Count == 0) continue;
            withLikely++;
            foreach (var x in c) names[x.Name] = names.GetValueOrDefault(x.Name) + 1;
        }
        Console.WriteLine($"[survey] {ecus} ECUs parsed ({errors} failed), {withLikely} with an adaptation-reset-looking request");
        foreach (var kv in names.OrderByDescending(k => k.Value).Take(40)) Console.WriteLine($"[survey] {kv.Value,5}  {kv.Key}");
        Assert.True(ecus > 0);
    }
}
