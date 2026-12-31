using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.U2D;

namespace ZKube.Presentation.Tests
{
    public sealed class LateAtlasTests
    {
        [Test] public void EveryAtlasAnswersUnitysRequestByItsTag()
        {
            var atlases = Resources.LoadAll<SpriteAtlas>("ZKube/Atlases");
            Assert.That(atlases, Is.Not.Empty);
            foreach (var atlas in atlases)
                Assert.That(BoardArt.LateAtlas(atlas.tag), Is.SameAs(atlas), atlas.tag + " answers its own request");
        }
    }
}
