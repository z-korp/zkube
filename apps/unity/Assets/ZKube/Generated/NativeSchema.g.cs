using System;

namespace ZKube.Core.Generated
{
    public static class NativeSchema
    {
        public const ushort AbiVersion = 2;
        public const int RunConfigLength = 88;
        public const int RunStateLength = 231;
        public const int ResponseCapacity = 16384;
    }
    public enum CorePhase : byte
    {
        Playing = 1,
        AwaitingVrf = 2,
        LevelComplete = 3,
        Finished = 4,
    }
    public enum NativeStatus : int
    {
        Success = 0,
        InvalidPointer = 1,
        InvalidLength = 2,
        UnsupportedVersion = 3,
        UnknownOperation = 4,
        OutputTooSmall = 5,
        InvalidEncoding = 6,
        Panic = 7,
        InvalidRules = 100,
        InvalidActionOrder = 101,
        InvalidVrfOrder = 102,
        InvalidPhase = 103,
        Overflow = 104,
        MoveLimitReached = 110,
        MissingNextRow = 111,
        RowAlreadyAvailable = 112,
        InvalidExpectedMove = 113,
        NoBonusCharge = 114,
        NoRerollAvailable = 115,
        RerollRequiresVrf = 116,
        InvalidRow = 120,
        InvalidColumn = 121,
        EmptySelection = 122,
        SelectionInsideBlock = 123,
        InvalidBlock = 124,
        DestinationOccupied = 125,
        IncoherentRow = 126,
        CapacityExceeded = 127,
        ZeroTotalWeight = 200,
        NoEmptyWeight = 201,
        NoBlockWeight = 202,
        InvalidOpeningHeight = 203,
        InvalidGeneratedRow = 204,
        InvalidLadderRank = 300,
        InvalidWholeUnit = 310,
        ZeroWeight = 312,
        InvalidEntryPrice = 313,
        InvalidRank = 314,
        FieldTooWide = 315,
    }
    public enum PresentationKind : byte
    {
        BlockMoved = 1,
        RowsCleared = 2,
        RowInserted = 3,
        BonusApplied = 4,
        BoardReplaced = 5,
        PreviewChanged = 6,
        Terminal = 7,
        PerfectClear = 8,
    }
    public static class PresentationSchema
    {
        public static int PayloadLength(PresentationKind kind)
        {
            switch (kind)
            {
                case PresentationKind.BlockMoved: return 6;
                case PresentationKind.RowsCleared: return 2;
                case PresentationKind.RowInserted: return 8;
                case PresentationKind.BonusApplied: return 11;
                case PresentationKind.BoardReplaced: return 80;
                case PresentationKind.PreviewChanged: return 9;
                case PresentationKind.Terminal: return 1;
                case PresentationKind.PerfectClear: return 1;
                default: throw new ArgumentException("Unknown presentation event");
            }
        }
    }

    public static class NativeOperation
    {
        public const uint BuildConfig = 1;
        public const uint Reconcile = 2;
        public const uint Initialize = 3;
        public const uint ApplyVrf = 4;
        public const uint PlayMove = 5;
        public const uint ApplyBonus = 6;
        public const uint RequestReroll = 7;
        public const uint Finish = 8;
        public const uint Summary = 9;
        public const uint Daily = 12;
        public const uint CampaignMoveBudget = 13;
        public const uint LadderPoints = 14;
        public const uint LadderTier = 15;
        public const uint LadderTierFloor = 16;
        public const uint DailyBoardPools = 17;
        public const uint BoardWidth = 18;
        public const uint PayoutForRank = 19;
        public const uint LocalRowRandomness = 22;
        public const uint CampaignProgress = 24;
        public const uint CampaignRules = 25;
        public const uint RecordLocalCampaignResult = 26;
        public const uint BoardOrder = 28;
        public const uint DayAt = 29;
        public const uint ObserveVrf = 30;
    }
    public static class NativeRequest
    {
        public static byte[] Initialize(byte[] Config)
        {
            var bytes = new byte[90];
            NativeWire.Write(bytes, 0, 2, NativeSchema.AbiVersion);
            NativeWire.Copy(Config, bytes, 2, 88);
            return bytes;
        }
        public static byte[] ApplyVrf(byte[] Config, byte[] State, uint Counter, byte[] Output)
        {
            var bytes = new byte[357];
            NativeWire.Write(bytes, 0, 2, NativeSchema.AbiVersion);
            NativeWire.Copy(Config, bytes, 2, 88);
            NativeWire.Copy(State, bytes, 90, 231);
            NativeWire.Write(bytes, 321, 4, Counter);
            NativeWire.Copy(Output, bytes, 325, 32);
            return bytes;
        }
        public static byte[] PlayMove(byte[] Config, byte[] State, uint Action, ushort ExpectedMove, byte Row, byte Start, byte Destination)
        {
            var bytes = new byte[330];
            NativeWire.Write(bytes, 0, 2, NativeSchema.AbiVersion);
            NativeWire.Copy(Config, bytes, 2, 88);
            NativeWire.Copy(State, bytes, 90, 231);
            NativeWire.Write(bytes, 321, 4, Action);
            NativeWire.Write(bytes, 325, 2, ExpectedMove);
            NativeWire.Write(bytes, 327, 1, Row);
            NativeWire.Write(bytes, 328, 1, Start);
            NativeWire.Write(bytes, 329, 1, Destination);
            return bytes;
        }
        public static byte[] ApplyBonus(byte[] Config, byte[] State, uint Action, byte Row, byte Column)
        {
            var bytes = new byte[327];
            NativeWire.Write(bytes, 0, 2, NativeSchema.AbiVersion);
            NativeWire.Copy(Config, bytes, 2, 88);
            NativeWire.Copy(State, bytes, 90, 231);
            NativeWire.Write(bytes, 321, 4, Action);
            NativeWire.Write(bytes, 325, 1, Row);
            NativeWire.Write(bytes, 326, 1, Column);
            return bytes;
        }
        public static byte[] RequestReroll(byte[] Config, byte[] State, uint Action)
        {
            var bytes = new byte[325];
            NativeWire.Write(bytes, 0, 2, NativeSchema.AbiVersion);
            NativeWire.Copy(Config, bytes, 2, 88);
            NativeWire.Copy(State, bytes, 90, 231);
            NativeWire.Write(bytes, 321, 4, Action);
            return bytes;
        }
        public static byte[] Finish(byte[] Config, byte[] State, byte Reason)
        {
            var bytes = new byte[322];
            NativeWire.Write(bytes, 0, 2, NativeSchema.AbiVersion);
            NativeWire.Copy(Config, bytes, 2, 88);
            NativeWire.Copy(State, bytes, 90, 231);
            NativeWire.Write(bytes, 321, 1, Reason);
            return bytes;
        }
        public static byte[] Summary(byte[] State)
        {
            var bytes = new byte[233];
            NativeWire.Write(bytes, 0, 2, NativeSchema.AbiVersion);
            NativeWire.Copy(State, bytes, 2, 231);
            return bytes;
        }
        public static byte[] Daily(uint Day)
        {
            var bytes = new byte[6];
            NativeWire.Write(bytes, 0, 2, NativeSchema.AbiVersion);
            NativeWire.Write(bytes, 2, 4, Day);
            return bytes;
        }
        public static byte[] CampaignMoveBudget(byte Level, byte Tier)
        {
            var bytes = new byte[4];
            NativeWire.Write(bytes, 0, 2, NativeSchema.AbiVersion);
            NativeWire.Write(bytes, 2, 1, Level);
            NativeWire.Write(bytes, 3, 1, Tier);
            return bytes;
        }
        public static byte[] LadderPoints(uint Qualified, uint Rank)
        {
            var bytes = new byte[10];
            NativeWire.Write(bytes, 0, 2, NativeSchema.AbiVersion);
            NativeWire.Write(bytes, 2, 4, Qualified);
            NativeWire.Write(bytes, 6, 4, Rank);
            return bytes;
        }
        public static byte[] LadderTier(ulong Points)
        {
            var bytes = new byte[10];
            NativeWire.Write(bytes, 0, 2, NativeSchema.AbiVersion);
            NativeWire.Write(bytes, 2, 8, Points);
            return bytes;
        }
        public static byte[] LadderTierFloor(byte Tier)
        {
            var bytes = new byte[3];
            NativeWire.Write(bytes, 0, 2, NativeSchema.AbiVersion);
            NativeWire.Write(bytes, 2, 1, Tier);
            return bytes;
        }
        public static byte[] DailyBoardPools(ulong Pool, uint ThemeQualified)
        {
            var bytes = new byte[14];
            NativeWire.Write(bytes, 0, 2, NativeSchema.AbiVersion);
            NativeWire.Write(bytes, 2, 8, Pool);
            NativeWire.Write(bytes, 10, 4, ThemeQualified);
            return bytes;
        }
        public static byte[] BoardWidth(ulong Pool, uint Qualified)
        {
            var bytes = new byte[14];
            NativeWire.Write(bytes, 0, 2, NativeSchema.AbiVersion);
            NativeWire.Write(bytes, 2, 8, Pool);
            NativeWire.Write(bytes, 10, 4, Qualified);
            return bytes;
        }
        public static byte[] PayoutForRank(ulong Pool, byte[] Denominator, uint Rank)
        {
            var bytes = new byte[30];
            NativeWire.Write(bytes, 0, 2, NativeSchema.AbiVersion);
            NativeWire.Write(bytes, 2, 8, Pool);
            NativeWire.Copy(Denominator, bytes, 10, 16);
            NativeWire.Write(bytes, 26, 4, Rank);
            return bytes;
        }
        public static byte[] LocalRowRandomness(byte[] Seed, byte SeedLength, uint Counter)
        {
            var bytes = new byte[39];
            NativeWire.Write(bytes, 0, 2, NativeSchema.AbiVersion);
            NativeWire.Copy(Seed, bytes, 2, 32);
            NativeWire.Write(bytes, 34, 1, SeedLength);
            NativeWire.Write(bytes, 35, 4, Counter);
            return bytes;
        }
        public static byte[] CampaignProgress(byte[] Stars, byte[] Incoming)
        {
            var bytes = new byte[127];
            NativeWire.Write(bytes, 0, 2, NativeSchema.AbiVersion);
            NativeWire.Copy(Stars, bytes, 2, 100);
            NativeWire.Copy(Incoming, bytes, 102, 25);
            return bytes;
        }
        public static byte[] CampaignRules(byte Realm, byte Level, byte Tier, byte[] Primary, byte[] Secondary)
        {
            var bytes = new byte[11];
            NativeWire.Write(bytes, 0, 2, NativeSchema.AbiVersion);
            NativeWire.Write(bytes, 2, 1, Realm);
            NativeWire.Write(bytes, 3, 1, Level);
            NativeWire.Write(bytes, 4, 1, Tier);
            NativeWire.Copy(Primary, bytes, 5, 3);
            NativeWire.Copy(Secondary, bytes, 8, 3);
            return bytes;
        }
        public static byte[] RecordLocalCampaignResult(byte[] Stars, byte Realm, byte Level, byte[] State)
        {
            var bytes = new byte[335];
            NativeWire.Write(bytes, 0, 2, NativeSchema.AbiVersion);
            NativeWire.Copy(Stars, bytes, 2, 100);
            NativeWire.Write(bytes, 102, 1, Realm);
            NativeWire.Write(bytes, 103, 1, Level);
            NativeWire.Copy(State, bytes, 104, 231);
            return bytes;
        }
        public static byte[] BoardOrder(ulong LeftMetric, byte[] LeftTime, byte[] LeftOwner, ulong RightMetric, byte[] RightTime, byte[] RightOwner)
        {
            var bytes = new byte[98];
            NativeWire.Write(bytes, 0, 2, NativeSchema.AbiVersion);
            NativeWire.Write(bytes, 2, 8, LeftMetric);
            NativeWire.Copy(LeftTime, bytes, 10, 8);
            NativeWire.Copy(LeftOwner, bytes, 18, 32);
            NativeWire.Write(bytes, 50, 8, RightMetric);
            NativeWire.Copy(RightTime, bytes, 58, 8);
            NativeWire.Copy(RightOwner, bytes, 66, 32);
            return bytes;
        }
        public static byte[] DayAt(byte[] Timestamp)
        {
            var bytes = new byte[10];
            NativeWire.Write(bytes, 0, 2, NativeSchema.AbiVersion);
            NativeWire.Copy(Timestamp, bytes, 2, 8);
            return bytes;
        }
        public static byte[] ObserveVrf(byte[] Config, byte[] State, byte[] Observed)
        {
            var bytes = new byte[552];
            NativeWire.Write(bytes, 0, 2, NativeSchema.AbiVersion);
            NativeWire.Copy(Config, bytes, 2, 88);
            NativeWire.Copy(State, bytes, 90, 231);
            NativeWire.Copy(Observed, bytes, 321, 231);
            return bytes;
        }
    }
    public sealed class BuildConfigRequest
    {
        public const int ByteLength = 87;
        public byte[] RulesHash { get; set; } = new byte[32];
        public byte[] InitialReplay { get; set; } = new byte[32];
        public ushort MaxMoves { get; set; }
        public byte BonusType { get; set; }
        public byte Trigger { get; set; }
        public ushort TriggerThreshold { get; set; }
        public byte StartingHeight { get; set; }
        public byte TierPolicy { get; set; }
        public byte FixedTier { get; set; }
        public uint PointsRequired { get; set; }
        public byte PrimaryKind { get; set; }
        public byte PrimaryValue { get; set; }
        public byte PrimaryCount { get; set; }
        public byte SecondaryKind { get; set; }
        public byte SecondaryValue { get; set; }
        public byte SecondaryCount { get; set; }
        public byte ObjectiveKind { get; set; }
        public byte ObjectiveValue { get; set; }
        public byte[] Encode()
        {
            var bytes = new byte[ByteLength];
            NativeWire.Write(bytes, 0, 2, NativeSchema.AbiVersion);
            NativeWire.Copy(RulesHash, bytes, 2, 32);
            NativeWire.Copy(InitialReplay, bytes, 34, 32);
            NativeWire.Write(bytes, 66, 2, MaxMoves);
            NativeWire.Write(bytes, 68, 1, BonusType);
            NativeWire.Write(bytes, 69, 1, Trigger);
            NativeWire.Write(bytes, 70, 2, TriggerThreshold);
            NativeWire.Write(bytes, 72, 1, StartingHeight);
            NativeWire.Write(bytes, 73, 1, TierPolicy);
            NativeWire.Write(bytes, 74, 1, FixedTier);
            NativeWire.Write(bytes, 75, 4, PointsRequired);
            NativeWire.Write(bytes, 79, 1, PrimaryKind);
            NativeWire.Write(bytes, 80, 1, PrimaryValue);
            NativeWire.Write(bytes, 81, 1, PrimaryCount);
            NativeWire.Write(bytes, 82, 1, SecondaryKind);
            NativeWire.Write(bytes, 83, 1, SecondaryValue);
            NativeWire.Write(bytes, 84, 1, SecondaryCount);
            NativeWire.Write(bytes, 85, 1, ObjectiveKind);
            NativeWire.Write(bytes, 86, 1, ObjectiveValue);
            return bytes;
        }
        public static BuildConfigRequest Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length != ByteLength) throw new ArgumentException("Invalid BuildConfigRequest byte length");
            if (NativeWire.Read(bytes, 0, 2) != NativeSchema.AbiVersion) throw new ArgumentException("Unsupported request version");
            return new BuildConfigRequest
            {
                RulesHash = NativeWire.Bytes(bytes, 2, 32),
                InitialReplay = NativeWire.Bytes(bytes, 34, 32),
                MaxMoves = (ushort)NativeWire.Read(bytes, 66, 2),
                BonusType = bytes[68],
                Trigger = bytes[69],
                TriggerThreshold = (ushort)NativeWire.Read(bytes, 70, 2),
                StartingHeight = bytes[72],
                TierPolicy = bytes[73],
                FixedTier = bytes[74],
                PointsRequired = (uint)NativeWire.Read(bytes, 75, 4),
                PrimaryKind = bytes[79],
                PrimaryValue = bytes[80],
                PrimaryCount = bytes[81],
                SecondaryKind = bytes[82],
                SecondaryValue = bytes[83],
                SecondaryCount = bytes[84],
                ObjectiveKind = bytes[85],
                ObjectiveValue = bytes[86],
            };
        }
    }

    public sealed class ReconcileRequest
    {
        public const int ByteLength = 256;
        public byte[] Config { get; set; } = new byte[88];
        public byte Phase { get; set; }
        public byte EndReason { get; set; }
        public byte BonusType { get; set; }
        public byte BonusCharges { get; set; }
        public byte RerollCharges { get; set; }
        public byte ComboCounter { get; set; }
        public byte MaxCombo { get; set; }
        public byte Streak { get; set; }
        public byte ChargesEarned { get; set; }
        public ushort LevelLinesCleared { get; set; }
        public ushort Moves { get; set; }
        public uint ActionCounter { get; set; }
        public uint VrfRequestCounter { get; set; }
        public uint PendingVrfCounter { get; set; }
        public uint Score { get; set; }
        public uint DailyScore { get; set; }
        public ulong ObjectiveTotal { get; set; }
        public uint PressureScore { get; set; }
        public byte[] Grid { get; set; } = new byte[80];
        public byte HasNextRow { get; set; }
        public byte[] NextRow { get; set; } = new byte[8];
        public byte[] ReplayHash { get; set; } = new byte[32];
        public byte[] Encode()
        {
            var bytes = new byte[ByteLength];
            NativeWire.Write(bytes, 0, 2, NativeSchema.AbiVersion);
            NativeWire.Copy(Config, bytes, 2, 88);
            NativeWire.Write(bytes, 90, 1, Phase);
            NativeWire.Write(bytes, 91, 1, EndReason);
            NativeWire.Write(bytes, 92, 1, BonusType);
            NativeWire.Write(bytes, 93, 1, BonusCharges);
            NativeWire.Write(bytes, 94, 1, RerollCharges);
            NativeWire.Write(bytes, 95, 1, ComboCounter);
            NativeWire.Write(bytes, 96, 1, MaxCombo);
            NativeWire.Write(bytes, 97, 1, Streak);
            NativeWire.Write(bytes, 98, 1, ChargesEarned);
            NativeWire.Write(bytes, 99, 2, LevelLinesCleared);
            NativeWire.Write(bytes, 101, 2, Moves);
            NativeWire.Write(bytes, 103, 4, ActionCounter);
            NativeWire.Write(bytes, 107, 4, VrfRequestCounter);
            NativeWire.Write(bytes, 111, 4, PendingVrfCounter);
            NativeWire.Write(bytes, 115, 4, Score);
            NativeWire.Write(bytes, 119, 4, DailyScore);
            NativeWire.Write(bytes, 123, 8, ObjectiveTotal);
            NativeWire.Write(bytes, 131, 4, PressureScore);
            NativeWire.Copy(Grid, bytes, 135, 80);
            NativeWire.Write(bytes, 215, 1, HasNextRow);
            NativeWire.Copy(NextRow, bytes, 216, 8);
            NativeWire.Copy(ReplayHash, bytes, 224, 32);
            return bytes;
        }
    }

    public sealed class RunSummary
    {
        public const int ByteLength = 194;
        public byte Phase { get; set; }
        public byte EndReason { get; set; }
        public byte ScoreEligible { get; set; }
        public byte BonusType { get; set; }
        public byte BonusCharges { get; set; }
        public byte RerollCharges { get; set; }
        public byte ChargesEarned { get; set; }
        public byte PrimaryProgress { get; set; }
        public byte LatchedStarSources { get; set; }
        public byte SecondaryProgress { get; set; }
        public byte CurrentTier { get; set; }
        public ushort Moves { get; set; }
        public uint ActionCounter { get; set; }
        public uint LastVrfCounter { get; set; }
        public uint Score { get; set; }
        public uint DailyScore { get; set; }
        public ulong ObjectiveTotal { get; set; }
        public uint PressureScore { get; set; }
        public byte[] Grid { get; set; } = new byte[80];
        public byte HasNextRow { get; set; }
        public byte[] NextRow { get; set; } = new byte[8];
        public byte[] ReplayHash { get; set; } = new byte[32];
        public byte[] RulesHash { get; set; } = new byte[32];
        public static RunSummary Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length != ByteLength) throw new ArgumentException("Invalid RunSummary byte length");
            return new RunSummary
            {
                Phase = bytes[0],
                EndReason = bytes[1],
                ScoreEligible = bytes[2],
                BonusType = bytes[3],
                BonusCharges = bytes[4],
                RerollCharges = bytes[5],
                ChargesEarned = bytes[6],
                PrimaryProgress = bytes[7],
                LatchedStarSources = bytes[8],
                SecondaryProgress = bytes[9],
                CurrentTier = bytes[10],
                Moves = (ushort)NativeWire.Read(bytes, 11, 2),
                ActionCounter = (uint)NativeWire.Read(bytes, 13, 4),
                LastVrfCounter = (uint)NativeWire.Read(bytes, 17, 4),
                Score = (uint)NativeWire.Read(bytes, 21, 4),
                DailyScore = (uint)NativeWire.Read(bytes, 25, 4),
                ObjectiveTotal = (ulong)NativeWire.Read(bytes, 29, 8),
                PressureScore = (uint)NativeWire.Read(bytes, 37, 4),
                Grid = NativeWire.Bytes(bytes, 41, 80),
                HasNextRow = bytes[121],
                NextRow = NativeWire.Bytes(bytes, 122, 8),
                ReplayHash = NativeWire.Bytes(bytes, 130, 32),
                RulesHash = NativeWire.Bytes(bytes, 162, 32),
            };
        }
    }

    public sealed class DailyInfo
    {
        public const int ByteLength = 19;
        public byte Realm { get; set; }
        public byte Kind { get; set; }
        public byte Value { get; set; }
        public ulong OpensAt { get; set; }
        public ulong FreezesAt { get; set; }
        public static DailyInfo Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length != ByteLength) throw new ArgumentException("Invalid DailyInfo byte length");
            return new DailyInfo
            {
                Realm = bytes[0],
                Kind = bytes[1],
                Value = bytes[2],
                OpensAt = (ulong)NativeWire.Read(bytes, 3, 8),
                FreezesAt = (ulong)NativeWire.Read(bytes, 11, 8),
            };
        }
    }

    public sealed class CampaignProgressSummary
    {
        public const int ByteLength = 284;
        public byte[] Stars { get; set; } = new byte[100];
        public byte[] Packed { get; set; } = new byte[25];
        public ushort Total { get; set; }
        public byte[] LevelUnlocked { get; set; } = new byte[100];
        public byte[] RealmUnlocked { get; set; } = new byte[10];
        public byte[] Cleared { get; set; } = new byte[10];
        public byte[] Perfected { get; set; } = new byte[10];
        public byte[] EmblemUnlocked { get; set; } = new byte[13];
        public byte[] EmblemGold { get; set; } = new byte[13];
        public byte StrongestEmblem { get; set; }
        public static CampaignProgressSummary Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length != ByteLength) throw new ArgumentException("Invalid CampaignProgressSummary byte length");
            return new CampaignProgressSummary
            {
                Stars = NativeWire.Bytes(bytes, 0, 100),
                Packed = NativeWire.Bytes(bytes, 100, 25),
                Total = (ushort)NativeWire.Read(bytes, 125, 2),
                LevelUnlocked = NativeWire.Bytes(bytes, 127, 100),
                RealmUnlocked = NativeWire.Bytes(bytes, 227, 10),
                Cleared = NativeWire.Bytes(bytes, 237, 10),
                Perfected = NativeWire.Bytes(bytes, 247, 10),
                EmblemUnlocked = NativeWire.Bytes(bytes, 257, 13),
                EmblemGold = NativeWire.Bytes(bytes, 270, 13),
                StrongestEmblem = bytes[283],
            };
        }
    }

    public static class NativeWire
    {
        public static ulong Read(byte[] bytes, int offset, int count)
        {
            if (bytes == null || count < 1 || count > 8 || offset < 0 || offset > bytes.Length - count)
                throw new ArgumentException("Invalid integer range");
            ulong value = 0;
            for (int i = 0; i < count; i++) value |= (ulong)bytes[offset + i] << (8 * i);
            return value;
        }
        public static void Write(byte[] bytes, int offset, int count, ulong value)
        {
            if (bytes == null || count < 1 || count > 8 || offset < 0 || offset > bytes.Length - count)
                throw new ArgumentException("Invalid integer range");
            if (count < 8 && value >> (count * 8) != 0) throw new ArgumentException("Integer overflow");
            for (int i = 0; i < count; i++) bytes[offset + i] = (byte)(value >> (8 * i));
        }
        public static byte[] Bytes(byte[] bytes, int offset, int count)
        {
            if (bytes == null || offset < 0 || count < 0 || offset > bytes.Length - count)
                throw new ArgumentException("Invalid byte range");
            var value = new byte[count];
            Buffer.BlockCopy(bytes, offset, value, 0, count);
            return value;
        }
        public static void Copy(byte[] source, byte[] target, int offset, int count)
        {
            if (source == null || source.Length != count) throw new ArgumentException("Invalid fixed byte length");
            Buffer.BlockCopy(source, 0, target, offset, count);
        }
    }
}
