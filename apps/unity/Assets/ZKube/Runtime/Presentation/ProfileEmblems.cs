using System;
using System.Collections.Generic;
using System.Linq;
using ZKube.Core.Generated;

namespace ZKube.Presentation
{
    public enum ProfileEmblemKind { Automatic, Guardian, Realm, World }
    public sealed class ProfileEmblemDefinition
    {
        public byte Id { get; }
        public ProfileEmblemKind Kind { get; }
        public byte Realm { get; }
        private readonly string name;
        public string Name => Kind == ProfileEmblemKind.Guardian ? PageCatalog.Load().Realm(Realm).guardianName : name ??
            (Kind == ProfileEmblemKind.Automatic ? Words.EmblemAutomatic : Kind == ProfileEmblemKind.Realm ? Words.EmblemRealm : Words.EmblemWorld);
        public ProfileEmblemDefinition(byte id, ProfileEmblemKind kind, byte realm, string name = null)
        { Id = id; Kind = kind; Realm = realm; this.name = name; }
    }
    public static class ProfileEmblems
    {
        public static readonly IReadOnlyList<ProfileEmblemDefinition> All = System.Array.AsReadOnly(new[] {
            new ProfileEmblemDefinition(0, ProfileEmblemKind.Automatic, 0),
            new ProfileEmblemDefinition(1, ProfileEmblemKind.Guardian, 1),
            new ProfileEmblemDefinition(2, ProfileEmblemKind.Guardian, 2),
            new ProfileEmblemDefinition(3, ProfileEmblemKind.Guardian, 3),
            new ProfileEmblemDefinition(4, ProfileEmblemKind.Guardian, 4),
            new ProfileEmblemDefinition(5, ProfileEmblemKind.Guardian, 5),
            new ProfileEmblemDefinition(6, ProfileEmblemKind.Guardian, 6),
            new ProfileEmblemDefinition(7, ProfileEmblemKind.Guardian, 7),
            new ProfileEmblemDefinition(8, ProfileEmblemKind.Guardian, 8),
            new ProfileEmblemDefinition(9, ProfileEmblemKind.Guardian, 9),
            new ProfileEmblemDefinition(10, ProfileEmblemKind.Guardian, 10),
            new ProfileEmblemDefinition(11, ProfileEmblemKind.Realm, 0),
            new ProfileEmblemDefinition(12, ProfileEmblemKind.World, 0)
        });
        public static byte Last => All.Max(emblem => emblem.Id);
        public static string Painting(byte id) => id == 11 ? SkinSlots.Emblem11 : id == 12 ? SkinSlots.Emblem12 :
            throw new ArgumentOutOfRangeException(nameof(id), "Only the achievement emblems have their own painting");
    }
}
