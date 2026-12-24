using System.Collections.Generic;
using System.Linq;
using SoundCalcs.UI.Shortcuts;
using Xunit;

namespace SoundCalcs.Tests
{
    public class ShortcutMapTests
    {
        [Fact]
        public void StandardKeysAreUniqueAndAllowed()
        {
            Assert.Equal(ShortcutMap.Actions.Count, ShortcutMap.Actions.Select(a => a.DefaultKeys).Distinct().Count());
            Assert.Equal(ShortcutMap.Actions.Count, ShortcutMap.Actions.Select(a => a.Id).Distinct().Count());
            var map = new ShortcutMap();
            foreach (ShortcutAction a in ShortcutMap.Actions)
            {
                Assert.Null(map.Set(a.Id, a.DefaultKeys));
                Assert.Equal(a.Id, map.ActionOn(a.DefaultKeys));
            }
            Assert.Null(map.Stored);
        }

        /// <summary>The keys the window had before they could be changed.</summary>
        [Theory]
        [InlineData("Ctrl+1", "PageModel")]
        [InlineData("Ctrl+2", "PageSpeakers")]
        [InlineData("Ctrl+3", "PageRoom")]
        [InlineData("Ctrl+4", "PageRun")]
        [InlineData("Ctrl+5", "PageResults")]
        [InlineData("Ctrl+Z", "Undo")]
        [InlineData("Ctrl+S", "Save")]
        public void EarlierKeysStillWork(string keys, string action) => Assert.Equal(action, new ShortcutMap().ActionOn(keys));

        [Fact]
        public void ChangedKeysWorkAndAreStored()
        {
            var map = new ShortcutMap();
            Assert.Null(map.Set("Save", "Ctrl+Shift+S"));
            Assert.Null(map.ActionOn("Ctrl+S"));
            Assert.Equal("Save", new ShortcutMap(map.Stored).ActionOn("Ctrl+Shift+S"));
            Assert.Null(map.Reset("Save"));
            Assert.Null(map.Stored);
        }

        [Theory]
        [InlineData("Ctrl+Z")]          // another action has them
        [InlineData("S")]               // would swallow typing
        [InlineData("Shift+S")]
        [InlineData("Ctrl+C")]
        [InlineData("Ctrl+Alt+S")]      // AltGr
        [InlineData("Alt+F4")]
        public void RefusesKeysThatWouldNotWork(string keys)
        {
            var map = new ShortcutMap();
            Assert.NotNull(map.Set("Save", keys));
            Assert.Null(map.Stored);
        }

        [Fact]
        public void AnActionCanBeWithoutKeysAndTheyAreFreeForAnother()
        {
            var map = new ShortcutMap();
            Assert.Null(map.Set("Undo", ""));
            Assert.Null(map.Set("Save", "Ctrl+Z"));
            Assert.NotNull(map.Reset("Undo"));
            var again = new ShortcutMap(map.Stored);
            Assert.Equal("Save", again.ActionOn("Ctrl+Z"));
            Assert.Equal("", again.KeysOf("Undo"));
            Assert.Null(again.ActionOn(""));
            Assert.Null(again.ActionOn(null));
        }

        [Fact]
        public void StoredKeysThatDoNotFitAreLeftOut()
        {
            var map = new ShortcutMap(new Dictionary<string, string> { ["Save"] = "Ctrl+Z", ["Undo"] = "K", ["Gone"] = "F9", ["Settings"] = "F9", ["PageRun"] = null });
            Assert.Equal("Ctrl+S", map.KeysOf("Save"));
            Assert.Equal("Ctrl+Z", map.KeysOf("Undo"));
            Assert.Equal("F9", map.KeysOf("Settings"));
            Assert.Equal("Ctrl+4", map.KeysOf("PageRun"));
        }

        [Fact]
        public void TooltipsShowTheKeys()
        {
            Assert.Equal("Undo the last action (Ctrl+Z)", ShortcutMap.WithKeys("Undo the last action", "Ctrl+Z"));
            Assert.Equal("Undo the last action", ShortcutMap.WithKeys("Undo the last action", ""));
        }
    }
}
