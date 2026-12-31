using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using ZKube.Core;
using ZKube.Core.Generated;

namespace ZKube.Tests.ProductReads
{
    public sealed partial class ProductReadTests
    {
        [Test] public async Task ABoardIsReadInTheShapeItsDailyGivesIt()
        {
            var e=await Environment.Create(); uint day=(uint)e.Fixture["inputs"]["oldDay"];
            var sealedCase=e.Fixture["boardCases"].Single(row=>(string)row["kind"]=="score"&&(string)row["variant"]=="sealed");
            var source=(JObject)sealedCase["envelope"];
            var finalized=e.Accounts.ArenaDaily(Envelope(sealedCase["daily"]),day);
            var running=e.Accounts.ArenaDaily(Envelope(PatchAccount(sealedCase["daily"],"ArenaDaily",("finalized_at",Number(0,8)))),day);
            var read=e.Accounts.ArenaBoard(Envelope(source),finalized,day,"score");
            Assert.That(read.Sealed,Is.True); Assert.That(read.SealedAt,Is.EqualTo((long)finalized["finalized_at"]));
            foreach(var bad in new[]{
                PatchAccount(source,"ArenaBoard",("width_count",Number(0,4))),
                PatchAccount(source,"ArenaBoard",("qualified_count",Number(0,4))),
                PatchAccount(source,"ArenaBoard",("capacity_limited",new byte[]{1})) })
                Assert.Throws<FormatException>(()=>e.Accounts.ArenaBoard(Envelope(bad),finalized,day,"score"));
            Assert.Throws<FormatException>(()=>e.Accounts.ArenaBoard(Envelope(source),running,day,"score"));
            Assert.Throws<FormatException>(()=>e.Accounts.ArenaBoard(Envelope(source),null,day,"score"));
            foreach(uint rows in new uint[]{0,1,2}){
                var live=e.Accounts.ArenaBoard(Envelope(Live(e,TwoRows(e,source),rows)),running,day,"score");
                Assert.That(live.Sealed,Is.False); Assert.That(live.SealedAt,Is.Zero); Assert.That(live.Rows.Count,Is.EqualTo(rows));
                Assert.That(live.Rows.Any(row=>row.Claimed),Is.False);
                if(rows>0) Assert.Throws<FormatException>(()=>e.Accounts.ArenaBoard(Envelope(Live(e,TwoRows(e,source),rows)),finalized,day,"score"));
            }
            var ragged=Live(e,TwoRows(e,source),1); ragged["data"]=Convert.ToBase64String(Convert.FromBase64String((string)ragged["data"]).Concat(new byte[1]).ToArray());
            Assert.Throws<FormatException>(()=>e.Accounts.ArenaBoard(Envelope(ragged),running,day,"score"));
            var planned=PatchAccount(Live(e,TwoRows(e,source),1),"ArenaBoard",("qualified_count",Number(1,4)));
            Assert.Throws<FormatException>(()=>e.Accounts.ArenaBoard(Envelope(planned),running,day,"score"));
            var emptyCase=e.Fixture["boardCases"].Single(row=>(string)row["variant"]=="empty");
            var initialized=e.Accounts.ArenaBoard(Envelope(emptyCase["envelope"]),e.Accounts.ArenaDaily(Envelope(emptyCase["daily"]),day),day,"score");
            Assert.That(initialized.Sealed,Is.True); Assert.That(initialized.Rows,Is.Empty,"a Daily nobody qualified in seals an empty board");
        }

        [Test] public async Task SealedAndLiveRowsRequirePositiveMetricsAndCanonicalOrdering()
        {
            var e=await Environment.Create(); uint day=(uint)e.Fixture["inputs"]["oldDay"];
            var sealedCase=e.Fixture["boardCases"].Single(row=>(string)row["kind"]=="score"&&(string)row["variant"]=="sealed");
            var source=(JObject)sealedCase["envelope"];
            var finalized=e.Accounts.ArenaDaily(Envelope(sealedCase["daily"]),day);
            var running=e.Accounts.ArenaDaily(Envelope(PatchAccount(sealedCase["daily"],"ArenaDaily",("finalized_at",Number(0,8)))),day);
            var valid=TwoRows(e,source); Assert.That(e.Accounts.ArenaBoard(Envelope(valid),finalized,day,"score").Rows.Count,Is.EqualTo(2));
            var badTime=PatchBoardRow(e,valid,1,"score",Number(10,4)); badTime=PatchBoardRow(e,badTime,1,"finalized_at",Number(1,8));
            var badWallet=PatchBoardRow(e,valid,0,"player",ZKube.Integration.SolanaAddress.Bytes(PublicOwner(255)));
            badWallet=PatchBoardRow(e,badWallet,1,"score",Number(10,4));
            foreach(var bad in new[]{PatchBoardRow(e,valid,0,"score",Number(0,4)),PatchBoardRow(e,valid,1,"score",Number(11,4)),
                PatchBoardRow(e,valid,0,"finalized_at",Number(ulong.MaxValue,8)),badTime,badWallet}){
                Assert.Throws<FormatException>(()=>e.Accounts.ArenaBoard(Envelope(bad),finalized,day,"score"));
                Assert.Throws<FormatException>(()=>e.Accounts.ArenaBoard(Envelope(Live(e,bad,2)),running,day,"score"));
            }
            var themeCase=e.Fixture["boardCases"].Single(row=>(string)row["kind"]=="theme"&&(string)row["variant"]=="sealed");
            Assert.Throws<FormatException>(()=>e.Accounts.ArenaBoard(Envelope(PatchBoardRow(e,(JObject)themeCase["envelope"],0,"objective_total",Number(0,8))),
                e.Accounts.ArenaDaily(Envelope(themeCase["daily"]),day),day,"theme"));
        }

        [Test] public async Task ClaimablePayoutRequiresNativePlanAndFinalizedDailyEconomicBinding()
        {
            var e=await Environment.Create(); uint day=(uint)e.Fixture["inputs"]["oldDay"];
            var board=(JObject)e.Fixture["boardCases"].Single(row=>(string)row["kind"]=="score"&&(string)row["variant"]=="sealed")["envelope"];
            var width=NativeEngine.BoardWidth(1000000000,1); var denominator=NativeWire.Bytes(width,4,16);
            ulong paid=NativeEngine.PayoutForRank(1000000000,denominator,1);
            board=PatchAccount(board,"ArenaBoard",("denominator",denominator),("paid_lamports",Number(paid,8)),("rollover_lamports",Number(1000000000-paid,8)),("claimed_lamports",Number(0,8)));
            var daily=PatchAccount(e.Fixture["accounts"]["oldDaily"],"ArenaDaily",("score_qualified_players",Number(1,4)),("theme_qualified_players",Number(1,4)),
                ("ledger.payout_lamports",Number(2000000000,8)),("ledger.rollover_out_lamports",Number(0,8)));
            e.Http.Put(daily); e.Http.Put(board);
            var result=(await e.Queries.SettledBoards(day)).Value;
            Assert.That(result.Score.ClaimStatus,Is.EqualTo("claimable")); Assert.That(result.Score.Yours.PayoutLamports,Is.EqualTo(paid));
            foreach(var bad in new[]{PatchAccount(board,"ArenaBoard",("pool_lamports",Number(1000000001,8))),
                PatchAccount(board,"ArenaBoard",("paid_lamports",Number(0,8))),PatchAccount(board,"ArenaBoard",("rollover_lamports",Number(1,8))),
                PatchAccount(board,"ArenaBoard",("claimed_lamports",Number(1,8))),PatchAccount(board,"ArenaBoard",("denominator",new byte[16]))}) {
                e.Http.Put(bad); await ZKube.Integration.Tests.AsyncAssert.Throws<FormatException>(async()=>{await e.Queries.SettledBoards(day);});
            }
            e.Http.Put(board);
            foreach(var bad in new[]{PatchAccount(daily,"ArenaDaily",("score_qualified_players",Number(2,4))),
                PatchAccount(daily,"ArenaDaily",("ledger.payout_lamports",Number(2000000002,8))),PatchAccount(daily,"ArenaDaily",("finalized_at",Number(0,8)))}) {
                e.Http.Put(bad); await ZKube.Integration.Tests.AsyncAssert.Throws<FormatException>(async()=>{await e.Queries.SettledBoards(day);});
            }
            e.Http.Remove(daily); Assert.That((await e.Queries.SettledBoards(day)).Value.Score.ClaimStatus,Is.EqualTo("unavailable"));
        }

        private static JObject Live(Environment e, JObject source, uint rows)
        {
            var result = PatchAccount(source,"ArenaBoard",("payout_count",Number(0,4)),("width_count",Number(0,4)),("qualified_count",Number(0,4)),
                ("denominator",new byte[16]),("pool_lamports",Number(0,8)),("paid_lamports",Number(0,8)),("rollover_lamports",Number(0,8)),
                ("claimed_lamports",Number(0,8)),("claimed_count",Number(0,4)));
            byte[] data = Convert.FromBase64String((string)result["data"]);
            int rowBytes = Size(new JObject { ["defined"] = new JObject { ["name"] = "ArenaBoardEntry" } });
            result["data"] = Convert.ToBase64String(data.Take(checked(e.Accounts.FixedAccountBytes("ArenaBoard") + (int)rows * rowBytes)).ToArray());
            return result;
        }

        private static JObject TwoRows(Environment e,JObject source)
        {
            int header=e.Accounts.FixedAccountBytes("ArenaBoard"),rowBytes=Size(new JObject{["defined"]=new JObject{["name"]="ArenaBoardEntry"}});
            var result=PatchAccount(source,"ArenaBoard",("payout_count",Number(2,4)),("width_count",Number(2,4)),("qualified_count",Number(2,4)));
            byte[] prior=Convert.FromBase64String((string)result["data"]),data=new byte[header+rowBytes*2+1];
            Array.Copy(prior,data,header+rowBytes); Array.Copy(prior,header,data,header+rowBytes,rowBytes); result["data"]=Convert.ToBase64String(data);
            result=PatchBoardRow(e,result,0,"score",Number(10,4)); result=PatchBoardRow(e,result,1,"score",Number(5,4));
            result=PatchBoardRow(e,result,0,"player",ZKube.Integration.SolanaAddress.Bytes(PublicOwner(1)));
            return PatchBoardRow(e,result,1,"player",ZKube.Integration.SolanaAddress.Bytes(PublicOwner(2)));
        }
        private static JObject PatchBoardRow(Environment e,JObject source,uint position,string field,byte[] value)
        {
            var result=(JObject)source.DeepClone(); byte[] data=Convert.FromBase64String((string)source["data"]);
            int width=Size(new JObject{["defined"]=new JObject{["name"]="ArenaBoardEntry"}});
            var location=Locate("ArenaBoardEntry",new[]{field},0,checked(e.Accounts.FixedAccountBytes("ArenaBoard")+(int)position*width));
            if(value.Length!=location.Size)throw new ArgumentException("Wrong row mutation width");
            Array.Copy(value,0,data,location.Offset,value.Length); result["data"]=Convert.ToBase64String(data); return result;
        }
    }
}
