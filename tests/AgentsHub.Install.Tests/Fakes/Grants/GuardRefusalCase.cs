using AgentsHub.Install.Machine;
using static AgentsHub.Install.Tests.Fakes.Grants.GrantWorld;

namespace AgentsHub.Install.Tests.Fakes.Grants;

/// <summary>The grant guard's refusals: the arranged machine, the path, and the words the refusal must hold.</summary>
internal sealed record GuardRefusalCase(string Name, Action<GrantWorld> Arrange, string Path, string Expected)
{
    public static readonly GuardRefusalCase[] All =
    [
        new("refused: environment variable", _ => { }, @"C:\Users\%USERNAME%\m", "environment variable"),
        new("refused: \\\\?\\ path", _ => { }, @"\\?\C:\data\m", "not a local drive path"),
        new("refused: NT object path \\??\\", _ => { }, @"\??\C:\data\m", "not a local drive path"),
        new("refused: share", _ => { }, @"\\server\share\m", "not a local drive path"),
        new("refused: not full", _ => { }, @"data\m", "not a full path"),
        new("refused: stream", _ => { }, @"C:\data\m:alt", "names a stream"),
        new("refused: drive root", _ => { }, @"C:\", "a drive (or share) root"),
        new("refused: a link", w => w.Junction(@"C:\data\j", @"D:\other"), @"C:\data\j", @"behind the link C:\data\j"),
        new("refused: through a link", w => w.Junction(@"C:\data\j", @"D:\other"), @"C:\data\j\m", @"behind the link C:\data\j"),
        new("refused: reparse point leading elsewhere",
            w => w.ReparsePoint(@"C:\data\rp", LinkKind.Other, @"D:\elsewhere"), @"C:\data\rp", "behind the link"),
        new("refused: reparse point whose final path cannot be read",
            w => w.ReparsePoint(@"C:\data\rp", LinkKind.Other, null), @"C:\data\rp", "behind the link"),
        new("refused: a profile", _ => { }, Profile, $"is or contains {Profile}"),
        new("refused: above a profile", _ => { }, @"C:\Users", $"is or contains {Profile}"),
        new("refused: a protected directory", _ => { }, @"C:\Program Files", @"is or contains C:\Program Files"),
        new("refused: a profile's bare .claude", _ => { }, Profile + @"\.claude", "Claude configuration folder"),
        new("refused: subst drive onto a profile", w =>
        {
            w.Dir(@"S:\");
            w.Fake.Links.SetFinalPath(@"S:\", Profile + @"\");
            w.Dir(@"S:\m");
            w.Fake.Links.SetFinalPath(@"S:\m", Profile);
        }, @"S:\m", $"its final path is {Profile}"),
        new("refused: short name onto a profile", w =>
        {
            w.Dir(@"C:\Users\OWNER~1");
            w.Fake.Links.SetFinalPath(@"C:\Users\OWNER~1", Profile);
        }, @"C:\Users\OWNER~1", $"its final path is {Profile}"),
        new("refused: final path unreadable", w =>
        {
            w.Dir(@"C:\data\m");
            w.Fake.Links.SetFinalPath(@"C:\data\m", null);
        }, @"C:\data\m", "its final path cannot be resolved"),
        new("refused: final path on a share", w =>
        {
            w.Dir(@"M:\m");
            w.Fake.Links.SetFinalPath(@"M:\m", @"\\?\UNC\server\share\m");
        }, @"M:\m", "lies on a share or device"),
        new("refused: final path a drive root", w =>
        {
            w.Dir(@"C:\data\m");
            w.Fake.Links.SetFinalPath(@"C:\data\m", @"\\?\D:\");
        }, @"C:\data\m", "a drive root (the final path"),
    ];
}