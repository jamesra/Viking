using System;
using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking;
using Viking.ViewModels;
using Viking.VolumeModel;

namespace VikingCoreTests
{
    /// <summary>
    /// Pins <see cref="TileViewModelCache"/>: construct-once semantics of <c>FetchOrConstructTile</c>, the loser of a
    /// creation race being disposed while the caller gets the winner's view, and the checkpoint rule that evicts a tile
    /// only after a whole checkpoint interval without a fetch. No graphics device is needed: a <see cref="TileView"/>
    /// can be built and disposed without a texture, and <see cref="TileView.SectionLoadingCancelled"/> reports
    /// <c>AbortRequest</c>/<c>Dispose</c>. All tests are single threaded and drive the race through a test subclass.
    /// </summary>
    [TestClass]
    public class TileViewModelCacheTests
    {
        private static TileViewModel CreateModel(string textureName)
        {
            PositionNormalTextureVertex[] verticies =
            [
                new(new Vector3(0, 0, 0), Vector3.UnitZ, new Vector2(0, 0)),
                new(new Vector3(256, 0, 0), Vector3.UnitZ, new Vector2(1, 0)),
                new(new Vector3(256, 256, 0), Vector3.UnitZ, new Vector2(1, 1)),
                new(new Vector3(0, 256, 0), Vector3.UnitZ, new Vector2(0, 1)),
            ];
            string url = $"http://tiles.test/{textureName}.png";
            var key = TileUniqueKey.Create(4, "Grid", "TEM", 1, textureName);
            return new TileViewModel(key, verticies, [0, 1, 3, 3, 1, 2], url, textureName + ".png", 1);
        }

        private static string UniqueName(string prefix) => prefix + "-" + Guid.NewGuid().ToString("N");

        private static TileView FetchOrConstruct(TileViewModelCache cache, TileViewModel model) =>
            cache.FetchOrConstructTile(model, model.TextureFullPath, model.TextureCacheFilePath, "Grid", 1);

        /// <summary>Records the view offered to <c>Add</c> and optionally simulates another thread winning or a failing add.</summary>
        private sealed class ScriptedCache : TileViewModelCache
        {
            public TileView? Winner;
            public TileView? Offered;
            public bool ThrowOnAdd;

            public override bool Add(TileUniqueKey key, TileView value)
            {
                Offered = value;
                if (ThrowOnAdd)
                    throw new InvalidOperationException("add failed");
                if (Winner != null)
                {
                    // Another thread inserted the key between our Fetch and Add.
                    base.Add(key, Winner);
                    Winner = null;
                }
                return base.Add(key, value);
            }
        }

        [TestMethod]
        public void GetTile_ReturnsNullWhenKeyAbsent()
        {
            var cache = new TileViewModelCache();
            var model = CreateModel(UniqueName("absent"));

            Assert.IsNull(cache.GetTile(model.UniqueKey));
            Assert.IsFalse(cache.ContainsKey(model.UniqueKey));
        }

        [TestMethod]
        public void FetchOrConstructTile_SecondCallReturnsTheCachedView()
        {
            var cache = new TileViewModelCache();
            var model = CreateModel(UniqueName("twice"));

            TileView first = FetchOrConstruct(cache, model);
            TileView second = FetchOrConstruct(cache, model);

            Assert.IsNotNull(first);
            Assert.AreSame(first, second);
            Assert.AreSame(first, cache.GetTile(model.UniqueKey));
            Assert.AreEqual((long)first.Size, cache.CachedSize, "The entry is counted once, however many times it is fetched.");
            Assert.IsFalse(first.SectionLoadingCancelled);
        }

        [TestMethod]
        public void FetchOrConstructTile_LosingTheAddRaceReturnsTheWinnerAndDisposesTheLoser()
        {
            var model = CreateModel(UniqueName("race"));
            var cache = new ScriptedCache();
            cache.Winner = new TileView(model, model.TextureFullPath, model.TextureCacheFilePath, 1, model.TextureSize, "Grid");
            TileView winner = cache.Winner;

            TileView result = FetchOrConstruct(cache, model);

            Assert.AreSame(winner, result, "The caller must get the view that is in the cache.");
            Assert.AreSame(winner, cache.GetTile(model.UniqueKey));
            Assert.AreNotSame(winner, cache.Offered);
            Assert.IsTrue(cache.Offered!.SectionLoadingCancelled, "The loser's view is disposed (Dispose aborts its load).");
            Assert.IsFalse(winner.SectionLoadingCancelled, "The winner stays live.");
            Assert.AreEqual((long)winner.Size, cache.CachedSize, "Only the winner is counted.");
        }

        [TestMethod]
        public void FetchOrConstructTile_WhenAddThrowsTheViewIsDisposedAndNothingIsCached()
        {
            var model = CreateModel(UniqueName("throws"));
            var cache = new ScriptedCache { ThrowOnAdd = true };

            Assert.ThrowsExactly<InvalidOperationException>(() => FetchOrConstruct(cache, model));

            Assert.IsTrue(cache.Offered!.SectionLoadingCancelled);
            Assert.IsFalse(cache.ContainsKey(model.UniqueKey));
            Assert.AreEqual(0L, cache.CachedSize);
        }

        [TestMethod]
        public void Checkpoint_KeepsATileFetchedSinceTheLastCheckpointAndEvictsTheNextTimeIfUnused()
        {
            var cache = new TileViewModelCache();
            var model = CreateModel(UniqueName("checkpoint"));
            TileView tile = FetchOrConstruct(cache, model);

            cache.Checkpoint();   // new entries start as used: this only clears the flag
            Assert.IsTrue(cache.ContainsKey(model.UniqueKey));

            Assert.AreSame(tile, cache.GetTile(model.UniqueKey)); // marks it used again
            cache.Checkpoint();
            Assert.IsTrue(cache.ContainsKey(model.UniqueKey), "A tile drawn since the last checkpoint survives.");
            Assert.IsFalse(tile.SectionLoadingCancelled);

            cache.Checkpoint();   // not fetched since the previous checkpoint
            Assert.IsFalse(cache.ContainsKey(model.UniqueKey), "An unused tile is evicted.");
            Assert.IsNull(cache.GetTile(model.UniqueKey));
            Assert.AreEqual(0L, cache.CachedSize, "Eviction releases the entry's size.");
            Assert.IsTrue(tile.SectionLoadingCancelled, "Eviction aborts any pending load and disposes the view.");
        }

        [TestMethod]
        public void Checkpoint_EvictsOnlyTheUnusedTile()
        {
            var cache = new TileViewModelCache();
            var kept = CreateModel(UniqueName("kept"));
            var dropped = CreateModel(UniqueName("dropped"));
            TileView keptTile = FetchOrConstruct(cache, kept);
            FetchOrConstruct(cache, dropped);
            cache.Checkpoint();

            cache.GetTile(kept.UniqueKey);
            cache.Checkpoint();

            Assert.IsTrue(cache.ContainsKey(kept.UniqueKey));
            Assert.IsFalse(cache.ContainsKey(dropped.UniqueKey));
            Assert.AreEqual((long)keptTile.Size, cache.CachedSize);
        }
    }
}
