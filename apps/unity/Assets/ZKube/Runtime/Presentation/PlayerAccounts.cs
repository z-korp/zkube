using System.Threading.Tasks;
using UnityEngine;

namespace ZKube.Presentation
{
    public sealed class PlayerAccount
    {
        public string Name;
        public Texture2D Avatar;
    }

    public interface IPlayerAccounts
    {
        Task<PlayerAccount> SignIn();
        bool HasDailyLeaderboard { get; }
        void SubmitDailyScore(ulong score);
        Task<bool> ShowDailyLeaderboard();
        Task<ulong?> DailyTop();
    }

    public sealed class NoPlayerAccounts : IPlayerAccounts
    {
        public Task<PlayerAccount> SignIn() => Task.FromResult<PlayerAccount>(null);
        public bool HasDailyLeaderboard => false;
        public void SubmitDailyScore(ulong score) { }
        public Task<bool> ShowDailyLeaderboard() => Task.FromResult(false);
        public Task<ulong?> DailyTop() => Task.FromResult<ulong?>(null);
    }
}
