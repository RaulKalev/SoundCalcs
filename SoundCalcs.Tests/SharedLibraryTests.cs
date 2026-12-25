using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using SoundCalcs.Domain;
using SoundCalcs.IO;
using SoundCalcs.Report;
using SoundCalcs.UI.ViewModels;
using Xunit;

namespace SoundCalcs.Tests
{
    /// <summary>The library in a folder several people use at once, its pictures, and finding a speaker by kind and IP class.</summary>
    [Collection("Speaker library file")]     // SpeakerLibraryStore.FilePath and .Folder are shared
    public class SharedLibraryTests : IDisposable
    {
        readonly string _dir = Path.Combine(Path.GetTempPath(), "sc_shared_" + Guid.NewGuid().ToString("N"));
        readonly string _oldFile = SpeakerLibraryStore.FilePath, _oldFolder = SpeakerLibraryStore.Folder;

        public SharedLibraryTests()
        {
            Directory.CreateDirectory(Path.Combine(_dir, "team"));
            SpeakerLibraryStore.FilePath = Path.Combine(_dir, "computer", "speaker-library.json");
            SpeakerLibraryStore.Folder = Path.Combine(_dir, "team");
        }

        public void Dispose()
        {
            SpeakerLibraryStore.FilePath = _oldFile;
            SpeakerLibraryStore.Folder = _oldFolder;
            Directory.Delete(_dir, true);
        }

        string Team(params string[] parts) => Path.Combine(new[] { _dir, "team" }.Concat(parts).ToArray());

        static SpeakerLibraryEntry Speaker(string name, double level = 90, string file = "") => new SpeakerLibraryEntry
        {
            Name = name, Data = new SpeakerProfileMapping { SensitivityDb = level, OnAxisSplDb = level, DirectivityFilePath = file }, Sheet = new SpeakerSheet { Sensitivity1kDb = level }
        };

        static List<SpeakerLibraryEntry> Read()
        {
            Assert.True(SpeakerLibraryStore.TryRead(out var all, out string error));
            Assert.Null(error);
            return all;
        }

        static void Save(IReadOnlyList<SpeakerLibraryEntry> before, params SpeakerLibraryEntry[] after) => Assert.True(SpeakerLibraryStore.Save(before, after, out _));

        static string Names(IEnumerable<SpeakerLibraryEntry> all) => string.Join(", ", all.Select(e => $"{e.Name} {e.Data.SensitivityDb}"));

        // ------------------------------------------------------------------ several people

        [Fact]
        public void TwoWhoAddAtOnce_LoseNothing()
        {
            var mari = Read();
            var juri = Read();
            Save(mari, Speaker("A"));
            Save(juri, Speaker("B"));
            Assert.Equal("A 90, B 90", Names(Read()));
            Assert.Equal(new[] { "A.json", "B.json" }, Directory.GetFiles(Team("speakers")).Select(Path.GetFileName).OrderBy(f => f));
        }

        [Fact]
        public void Change_Delete_AndTheWayBack_TouchOnlyTheirOwn()
        {
            Save(Read(), Speaker("A"), Speaker("B"), Speaker("C"));
            var before = Read();
            var after = new[] { Speaker("A", 95), before[2] };             // A changed, B deleted
            Save(before, after);
            Save(Read(), Read().Concat(new[] { Speaker("D") }).ToArray());  // a colleague adds one
            Save(Read(), Read().Select(e => e.Name == "C" ? Speaker("C", 80) : e).ToArray());
            Assert.Equal("A 95, C 80, D 90", Names(Read()));
            // Undo puts A and B back and leaves what the colleague did
            Save(after, before.ToArray());
            Assert.Equal("A 90, B 90, C 80, D 90", Names(Read()));
        }

        [Fact]
        public void OnThisComputer_WhatAnotherRevitAddedStays()
        {
            SpeakerLibraryStore.Folder = "";
            var first = Read();
            var second = Read();
            Save(first, Speaker("A"));
            Save(second, Speaker("B"));
            Assert.Equal("A 90, B 90", Names(Read()));
            Assert.False(Directory.Exists(Team("speakers")));
        }

        [Fact]
        public void TheFolder_LeavesThisComputersFileAsItIs()
        {
            SpeakerLibraryStore.Folder = "";
            Save(Read(), Speaker("Mine"));
            string before = File.ReadAllText(SpeakerLibraryStore.FilePath);
            SpeakerLibraryStore.Folder = Team();
            Assert.Empty(Read());
            Save(Read(), Speaker("Ours"));
            Assert.Equal(before, File.ReadAllText(SpeakerLibraryStore.FilePath));
            Assert.True(SpeakerLibraryStore.TryReadComputer(out var mine, out _));
            Assert.Equal("Mine", mine.Single().Name);
            Assert.Equal("Ours", Read().Single().Name);
        }

        [Fact]
        public void MissingFolder_IsSaidAndNothingIsWritten()
        {
            Directory.Delete(Team());
            Assert.False(SpeakerLibraryStore.TryRead(out var none, out string error));
            Assert.Empty(none);
            Assert.Contains("can't be found", error);
            Assert.False(SpeakerLibraryStore.Save(none, new[] { Speaker("A") }, out error));
            Assert.Contains("can't be found", error);
            Assert.False(Directory.Exists(Team()));       // or the library would seem empty to everyone once Dropbox is back
        }

        [Fact]
        public void UnreadableFile_IsNamedAndKept()
        {
            Save(Read(), Speaker("A"));
            File.WriteAllText(Team("speakers", "B.json"), "{ half a fi");
            Assert.True(SpeakerLibraryStore.TryRead(out var all, out string error));
            Assert.Equal("A 90", Names(all));
            Assert.Contains("B.json", error);
            // A new speaker of that name gets another file
            Assert.True(SpeakerLibraryStore.Save(all, all.Concat(new[] { Speaker("B") }).ToList(), out _));
            Assert.Equal("{ half a fi", File.ReadAllText(Team("speakers", "B.json")));
            Assert.True(File.Exists(Team("speakers", "B (2).json")));
        }

        [Fact]
        public void ConflictedCopy_IsSaidAndTheRightOneIsUsed()
        {
            Save(Read(), Speaker("A"));
            File.WriteAllText(Team("speakers", "A (Mari's conflicted copy 2026-12-25).json"), File.ReadAllText(Team("speakers", "A.json")).Replace("90.0", "70.0"));
            Assert.True(SpeakerLibraryStore.TryRead(out var all, out string error));
            Assert.Equal("A 90", Names(all));
            Assert.Contains("A is there twice", error);
            Assert.Contains("conflicted copy", error);
        }

        [Fact]
        public void NamesThatDifferOnlyInWhatAFileNameCantHave_StayApart()
        {
            Save(Read(), Speaker("X 1/2"), Speaker("X 1-2", 80), Speaker("X 1:2", 70));
            Assert.Equal(3, Read().Count);
            var before = Read();
            Save(before, before.Where(e => e.Name != "X 1/2").ToArray());
            Assert.Equal(new[] { "X 1-2", "X 1:2" }, Read().Select(e => e.Name).OrderBy(n => n, StringComparer.Ordinal));
        }

        [Fact]
        public void NoHalfWrittenFilesAreLeft()
        {
            Save(Read(), Speaker("A"));
            Save(Read(), Speaker("A", 91));
            Assert.Equal(new[] { "A.json" }, Directory.GetFiles(Team("speakers")).Select(Path.GetFileName));
        }

        // ------------------------------------------------------------------ files beside the speakers

        [Fact]
        public void DirectivityFile_GoesAlong_AndIsFoundWhereverTheFolderIs()
        {
            string csv = Path.Combine(_dir, "polar.csv");
            File.WriteAllText(csv, "angle,125");
            Save(Read(), Speaker("Bosch X/1", 90, csv));
            Assert.Contains("\"directivity/Bosch X-1.csv\"", File.ReadAllText(Team("speakers", "Bosch X-1.json")));
            Assert.Equal(Team("directivity", "Bosch X-1.csv"), Read().Single().Data.DirectivityFilePath);

            // Another person's path to the same folder
            Directory.Move(Team(), Path.Combine(_dir, "moved"));
            SpeakerLibraryStore.Folder = Path.Combine(_dir, "moved");
            string there = Read().Single().Data.DirectivityFilePath;
            Assert.Equal("angle,125", File.ReadAllText(there));
            // Saved again: the same file, no copy of itself
            Save(Read(), Read().Concat(new[] { Speaker("Y") }).ToArray());
            Save(Read(), Read().Select(e => e.Name == "Y" ? e : Speaker(e.Name, 91, e.Data.DirectivityFilePath)).ToArray());
            Assert.Single(Directory.GetFiles(Path.Combine(_dir, "moved", "directivity")));
        }

        [Fact]
        public void DirectivityFile_OfOtherValues_NeverReplacesOneInUse()
        {
            string csv = Path.Combine(_dir, "polar.csv");
            File.WriteAllText(csv, "one");
            Save(Read(), Speaker("A", 90, csv));
            string used = Read().Single().Data.DirectivityFilePath;
            File.WriteAllText(csv, "two");
            Save(Read(), Speaker("A", 91, csv));
            Assert.Equal("one", File.ReadAllText(used));
            Assert.Equal("two", File.ReadAllText(Read().Single().Data.DirectivityFilePath));
        }

        [Fact]
        public void Picture_IsNamedAfterTheProduct()
        {
            SpeakerLibraryEntry product = SpeakerCatalogue.All.Single(e => e.Model == "LBC3086/41");
            Assert.Null(SpeakerPictures.Find(product));
            string photo = Path.Combine(_dir, "IMG_1.PNG");
            File.WriteAllBytes(photo, new byte[] { 1, 2, 3 });
            Assert.True(SpeakerPictures.Set(product, photo, out _));
            Assert.Equal(Team("pictures", "Bosch LBC3086-41.png"), SpeakerPictures.Find(product));
            Assert.Equal(new byte[] { 1, 2, 3 }, SpeakerPictures.Read(SpeakerPictures.Find(product)));
            // One's own version of the product shows it too
            Assert.NotNull(SpeakerPictures.Find(new SpeakerLibraryEntry { Name = "Ours", Manufacturer = "Bosch", Model = "LBC3086/41" }));

            // Another one takes its place, also of another format
            string jpg = Path.Combine(_dir, "new.jpg");
            File.WriteAllBytes(jpg, new byte[] { 4 });
            Assert.True(SpeakerPictures.Set(product, jpg, out _));
            Assert.Equal(new[] { "Bosch LBC3086-41.jpg" }, Directory.GetFiles(Team("pictures")).Select(Path.GetFileName));
            // The picture already in use, chosen again
            Assert.True(SpeakerPictures.Set(product, SpeakerPictures.Find(product), out _));
            Assert.Equal(new byte[] { 4 }, SpeakerPictures.Read(SpeakerPictures.Find(product)));

            Assert.False(SpeakerPictures.Set(product, Path.Combine(_dir, "a.bmp"), out string error));
            Assert.Contains("JPG or PNG", error);
            Assert.False(SpeakerPictures.Set(product, Path.Combine(_dir, "gone.png"), out _));
            Assert.Null(SpeakerPictures.Read(Path.Combine(_dir, "gone.png")));
        }

        [Fact]
        public void FolderChoice_IsKept_AndNotYetAskedIsToldApartFromThisComputer()
        {
            string Kept(string json) => JsonConvert.DeserializeObject<PluginSettings>(json, SettingsStore.JsonSettings).SpeakerLibraryFolder;
            Assert.Null(Kept("{}"));
            Assert.Null(Kept(JsonConvert.SerializeObject(new PluginSettings(), SettingsStore.JsonSettings)));
            foreach (string folder in new[] { "", @"C:\Users\mari\Dropbox\Speakers" })
                Assert.Equal(folder, Kept(JsonConvert.SerializeObject(new PluginSettings { SpeakerLibraryFolder = folder }, SettingsStore.JsonSettings)));
        }

        // ------------------------------------------------------------------ kinds and IP classes

        [Theory]
        [InlineData("IP65", "IP65", true, "IP65", false)]
        [InlineData("IP65", "IP44", true, "IP65", false)]
        [InlineData("IP65", "IP66", false, "IP65", false)]
        [InlineData("IP54", "IP65", false, "IP54", false)]
        [InlineData("IP28", "IP44", false, "IP28", false)]          // both numbers count
        [InlineData("ip 21C", "IP21", true, "IP21C", false)]
        [InlineData("IP66/67", "IP67", true, "IP66/67", false)]
        [InlineData("IPX4", "IP21", false, "IPX4", false)]
        [InlineData("IP32 with fire dome LBC3080/01", "IP32", true, "IP32", true)]
        [InlineData("", "IP21", false, "", false)]
        [InlineData("ripple 65", "IP21", false, "", false)]
        public void ProtectionClass_IsReadAndCompared(string text, string wanted, bool reached, string code, bool conditional)
        {
            Assert.Equal(reached, ProtectionClass.IsAtLeast(text, wanted));
            Assert.Equal(code, ProtectionClass.CodeOf(text));
            Assert.Equal(conditional, ProtectionClass.IsConditional(text));
        }

        [Fact]
        public void Filters_NarrowTheListDown()
        {
            var all = SpeakerCatalogue.All.Select(e => new SpeakerLibraryItem(e)).ToList();
            foreach (SpeakerKind kind in Enum.GetValues(typeof(SpeakerKind)).Cast<SpeakerKind>().Where(k => k != SpeakerKind.Unknown))
            {
                Assert.NotEqual("", SpeakerLibraryItem.NameOf(kind));
                Assert.All(all.Where(i => i.Matches("", "", kind)), i => Assert.Equal(kind, i.Kind));
                Assert.Contains(all, i => i.Matches("", "", kind));
            }
            Assert.All(all.Where(i => i.Matches("", "", SpeakerKind.Unknown, "IP65")), i => Assert.True(ProtectionClass.IsAtLeast(i.Entry.Sheet.Protection, "IP65")));
            int last = int.MaxValue;
            foreach (int n in ProtectionClass.Steps.Select(step => all.Count(i => i.Matches("", "", SpeakerKind.Unknown, step))))
            {
                Assert.True(n > 0 && n <= last);
                last = n;
            }
            Assert.Contains(all, i => i.Matches("lbc 3087", "Bosch", SpeakerKind.Recessed, "IP32") && i.ProtectionText == "IP32*");
            Assert.True(all.First(i => i.Name == "Bosch LBC3086/41").Matches("recessed", ""));
        }

        [Fact]
        public void En54_IsMarkedOnlyOnProductsTheLibraryHas()
        {
            var marked = SpeakerCatalogue.All.Where(e => e.Sheet.En54).ToList();
            Assert.Equal(SpeakerCatalogue.En54Names.OrderBy(n => n, StringComparer.Ordinal), marked.Select(e => e.Name));
            // The makers whose sheets never mention the standard
            Assert.All(marked, e => Assert.Contains(e.Manufacturer, new[] { "AMC", "Biamp", "Bosch", "TOA" }));
            Assert.All(marked.Where(e => e.Sheet.En54Certificate != ""), e => Assert.Matches(@"^(\d{4}-CPR-\d{4,9}|DoP \d\d-\d{3})$", e.Sheet.En54Certificate));
            Assert.All(SpeakerCatalogue.All.Where(e => !e.Sheet.En54), e => Assert.Equal("", e.Sheet.En54Certificate + e.Sheet.En54OnlyWith));
            // What a protection class needs, the certificate needs too: both are said on the same sheet
            Assert.All(marked.Where(e => e.Sheet.Protection.Contains("LBC308")), e => Assert.EndsWith(e.Sheet.En54OnlyWith, e.Sheet.Protection));
        }

        [Theory]
        [InlineData("Bosch LBC3099/41")]        // BS 5839-8 and EN 60849 only
        [InlineData("Bosch LHM0606/10")]        // the certified one on its sheet is a fire dome
        [InlineData("AMC EVAC 5")]              // the maker's declaration does not list the standard
        [InlineData("TOA BS-680U")]
        [InlineData("Biamp H10-G")]             // its version EN-H10-G is certified
        [InlineData("Crestron SAROS IC4T")]
        public void En54_ThatNobodyCertifies_IsNotStated(string name)
        {
            var item = new SpeakerLibraryItem(SpeakerCatalogue.All.First(e => e.Name.StartsWith(name)));
            Assert.False(item.En54);
            Assert.False(item.Matches("", "", en54: true));
            Assert.Equal("", item.En54Text);
            Assert.Equal("Not stated", item.Values.Single(v => v.Key == "EN 54-24").Value);
        }

        [Fact]
        public void En54_IsFilteredSearchedAndSaid()
        {
            var all = SpeakerCatalogue.All.Select(e => new SpeakerLibraryItem(e)).ToList();
            string Said(string name) => all.Single(i => i.Name == name).Values.Single(v => v.Key == "EN 54-24").Value;
            Assert.Equal(SpeakerCatalogue.En54Names.Count(), all.Count(i => i.Matches("", "", en54: true)));
            Assert.Equal(all.Where(i => i.En54), all.Where(i => i.Matches("en 54-24", "")));
            Assert.All(all.Where(i => i.Matches("", "Bosch", SpeakerKind.Column, "IP65", true)), i => Assert.True(i.En54 && i.Kind == SpeakerKind.Column));
            Assert.Equal("Certified", Said("Bosch LBC3018/01"));
            Assert.Equal("Certified (1438-CPR-0507)", Said("AMC SP 10EN"));
            Assert.Equal("Certified, only with fire dome LBC3081/02", Said("Bosch LBC3086/41"));
            Assert.Equal("Certified (1438-CPR-0550), only with the equaliser settings in the data sheet", Said("AMC HQ 15EN"));
            Assert.Equal("EN\u00a054-24*", all.Single(i => i.Name == "Bosch LBC3086/41").En54Text);
            Assert.Equal("EN\u00a054-24", all.Single(i => i.Name == "Bosch LBC3018/01").En54Text);
        }

        [Fact]
        public void Form_KeepsEn54_AndAPasteNeverTicksIt()
        {
            var d = new SpeakerDraft(SpeakerCatalogue.All.Single(e => e.Name == "AMC HQ 15EN"));
            Assert.True(d.TryBuild(out SpeakerLibraryEntry same), d.Problem);
            Assert.True(same.Sheet.En54);
            Assert.Equal("1438-CPR-0550", same.Sheet.En54Certificate);
            Assert.Equal("the equaliser settings in the data sheet", same.Sheet.En54OnlyWith);
            // Taken away, nothing of it stays behind
            d.En54 = false;
            Assert.True(d.TryBuild(out SpeakerLibraryEntry without), d.Problem);
            Assert.Equal("", without.Sheet.En54Certificate + without.Sheet.En54OnlyWith);

            var pasted = new SpeakerDraft(null) { Name = "Pasted" };
            pasted.Paste("1000 Hz 90\nPower 6 W\nLBC 3080/01 metal fire dome for ceiling loudspeakers, EN54-24 certified");
            Assert.False(pasted.En54);

            Save(Read(), same);
            Assert.Equal("1438-CPR-0550", Read().Single().Sheet.En54Certificate);
        }

        [Fact]
        public void Form_KeepsKindAndProtection()
        {
            var d = new SpeakerDraft(null) { Name = "Outside", LevelAt1k = "90", Kind = SpeakerKind.Horn, Protection = "ip 66" };
            Assert.True(d.TryBuild(out SpeakerLibraryEntry e), d.Problem);
            Assert.Equal(SpeakerKind.Horn, e.Sheet.Kind);
            Assert.True(ProtectionClass.IsAtLeast(e.Sheet.Protection, "IP66"));
            Assert.Equal(SpeakerKind.Horn, new SpeakerDraft(e).Kind);
            d.Protection = "waterproof";
            Assert.False(d.TryBuild(out _));
            Assert.Contains("IP", d.Problem);
            d.Protection = "";
            Assert.True(d.TryBuild(out _));

            d.Paste("1000 Hz 90\nProtection IP65\nPower 6 W");
            Assert.Equal("IP65", d.Protection);
        }

        [Fact]
        public void Form_OwnVersion_KeepsTheLevelOfNoise_UntilALevelIsTyped()
        {
            SpeakerLibraryEntry product = SpeakerCatalogue.All.First(e => e.Sheet.BroadbandDb != null && !e.Sheet.HasOctaveLevels);
            var d = new SpeakerDraft(product);
            Assert.True(d.TryBuild(out SpeakerLibraryEntry same), d.Problem);
            Assert.Equal(product.Sheet.BroadbandDb, same.Sheet.BroadbandDb);
            Assert.Equal(product.Data.SensitivityDb, same.Data.SensitivityDb);
            d.LevelAt1k = "77";
            Assert.True(d.TryBuild(out SpeakerLibraryEntry typed), d.Problem);
            Assert.Equal(77, typed.Data.SensitivityDb);
        }

        [Fact]
        public void SheetsSavedBeforeKinds_LoadUnchanged()
        {
            var s = JsonConvert.DeserializeObject<SpeakerSheet>(@"{""Sensitivity1kDb"":88.0,""Mounting"":1}", SettingsStore.JsonSettings);
            Assert.Equal(SpeakerKind.Unknown, s.Kind);
            Assert.Equal("", s.Protection);
            Assert.False(s.En54);
            Assert.Equal("", s.En54Certificate + s.En54OnlyWith);
            Assert.Null(s.BroadbandDb);
            Assert.Equal(88, s.LevelDb);
        }
    }
}
