
use anchor_lang::prelude::*;

use crate::error::ErrorCode;
use crate::state::arcade::DailyBoardKind;
use crate::state::arena_rules::DailyThemeSnapshot;

pub const PROTOCOL_CONFIG_SEED: &[u8] = b"protocol";
pub const PLAYER_STATE_SEED: &[u8] = b"player";
pub const ACTIVE_RUN_SEED: &[u8] = b"run";

pub const ACCOUNT_VERSION: u8 = zkube_core::PROTOCOL_ACCOUNT_VERSION;
#[doc = " Fresh-bootstrap player schema with one Arcade run slot and no spare bytes: a"]
#[doc = " new field means a new fresh bootstrap, which reallocates."]
pub const PLAYER_STATE_VERSION: u8 = zkube_core::PLAYER_STATE_ACCOUNT_VERSION;
pub const CAMPAIGN_STAR_BYTES: usize = zkube_core::CAMPAIGN_STAR_BYTES;
pub use zkube_core::{
    EMBLEM_AUTO, EMBLEM_FIRST_GUARDIAN, EMBLEM_REALM_CONQUEROR, EMBLEM_WORLD_PERFECT,
};
#[doc = " Run identifiers are per-player and begin at one on every fresh deployment."]

#[account]
#[derive(InitSpace, Default)]
pub struct ProtocolConfig {
    pub version: u8,
    pub authority: Pubkey,
    pub team_destination: Pubkey,
    #[doc = " Chain/deployment-specific replay domain used by canonical replay v2."]
    pub replay_domain: [u8; 32],
    pub paused: bool,
    #[doc = " Days below this absolute identifier are suspended; zero disables it."]
    pub suspended_until_day: u32,
    pub launch_day_id: u32,
    #[doc = " Highest prepared Daily; the next prepared Daily names it as predecessor."]
    pub last_prepared_day: u32,
    #[doc = " Last finalized Daily committed by the permanent result root."]
    pub last_daily_id: u32,
    pub daily_root: [u8; 32],
    pub bump: u8,
}

impl ProtocolConfig {
    #[doc = " Preparation is strictly increasing, so the prepared Dailies form one"]
    #[doc = " chain. Returns the predecessor the new Daily records."]
    pub fn record_prepared_daily(&mut self, day_id: u32) -> Result<u32> {
        require!(day_id > self.last_prepared_day, ErrorCode::InvalidPeriod);
        Ok(core::mem::replace(&mut self.last_prepared_day, day_id))
    }

    #[doc = " Appends the next member of the result root: exactly the Daily whose"]
    #[doc = " recorded predecessor is the last member, so no finalized Daily can be"]
    #[doc = " passed over. The first member is the one Daily from launch onward"]
    #[doc = " whose predecessor lies before launch: the launch day, or the day that"]
    #[doc = " took its place in the chain when a suspended launch day was skipped."]
    pub fn append_daily(
        &mut self,
        day_id: u32,
        predecessor_day: u32,
        result_hash: [u8; 32],
    ) -> Result<()> {
        require!(
            self.launch_day_id > 0
                && day_id >= self.launch_day_id
                && day_id > self.last_daily_id
                && if self.last_daily_id < self.launch_day_id {
                    predecessor_day < self.launch_day_id
                } else {
                    predecessor_day == self.last_daily_id
                },
            ErrorCode::InvalidPeriod
        );
        self.daily_root = zkube_core::sha256v_with::<crate::state::arcade::SolanaSha256>(&[
            b"zkube-arcade-daily-root-v1",
            &self.daily_root,
            &day_id.to_le_bytes(),
            &result_hash,
        ]);
        self.last_daily_id = day_id;
        Ok(())
    }
}

#[account]
#[derive(InitSpace)]
pub struct PlayerState {
    pub version: u8,
    pub owner: Pubkey,
    pub next_run_id: u64,
    #[doc = " Zero when the Arcade slot is idle."]
    pub active_run_id: u64,
    #[doc = " Base-layer reservation remains authoritative while the run PDA is"]
    #[doc = " delegated to an ephemeral rollup."]
    pub active_run_daily: Pubkey,
    pub active_run_deadline_at: i64,
    #[doc = " A deterministically expired run remains reserved until its delayed ER"]
    #[doc = " copy is committed and the orphan account is closed."]
    pub orphan_run_id: u64,
    #[doc = " Two bits per level for exactly ten zones of ten levels. Campaign stars"]
    #[doc = " are the sole progression source; all unlocks and badges are derived."]
    pub campaign_stars: [u8; CAMPAIGN_STAR_BYTES],
    #[doc = " Zero selects the strongest currently unlocked emblem automatically."]
    pub featured_emblem: u8,
    #[doc = " The two Daily boards keep separate records. They rank the same runs by"]
    #[doc = " different metrics, so one aggregate cannot say whether a player wins by"]
    #[doc = " total performance or by playing the day's theme — which is the whole"]
    #[doc = " reason the pot splits in two."]
    pub score_record: CompetitionRecord,
    pub theme_record: CompetitionRecord,
    #[doc = " One-way prepaid entries owned by this wallet identity."]
    pub kredit_balance: u64,
    #[doc = " Monotonic, non-monetary points accumulated by qualification and claims."]
    pub ladder_points: u64,
    #[doc = " Highest ladder tier ever reached; it never decreases, even through a reset."]
    pub highest_ladder_tier: u8,
    #[doc = " Ladder border the player has chosen to wear. Any tier they have ever"]
    #[doc = " reached stays available: a rank is earned once, and a border the player"]
    #[doc = " liked should not be taken back by a later reset."]
    pub featured_frame_tier: u8,
    #[doc = " Best `daily_score` ever recorded on a scored arcade run. A board keeps"]
    #[doc = " only payout-bearing rows and its accounts are recycled, so a personal"]
    #[doc = " best has nowhere else to survive."]
    pub best_daily_score: u32,
    #[doc = " Day identifier of the most recent paid entry, which the streak below"]
    #[doc = " is measured against."]
    pub last_entry_day_id: u32,
    #[doc = " Consecutive days carrying at least one paid entry."]
    pub entry_streak_days: u16,
    pub bump: u8,
}

impl PlayerState {
    pub fn initialize(owner: Pubkey, bump: u8) -> Self {
        Self {
            version: PLAYER_STATE_VERSION,
            owner,
            next_run_id: 1,
            active_run_id: 0,
            active_run_daily: Pubkey::default(),
            active_run_deadline_at: 0,
            orphan_run_id: 0,
            campaign_stars: [0; CAMPAIGN_STAR_BYTES],
            featured_emblem: EMBLEM_AUTO,
            score_record: CompetitionRecord::default(),
            theme_record: CompetitionRecord::default(),
            kredit_balance: 0,
            ladder_points: 0,
            highest_ladder_tier: 0,
            featured_frame_tier: 0,
            best_daily_score: 0,
            last_entry_day_id: 0,
            entry_streak_days: 0,
            bump,
        }
    }

    pub fn schema_valid(&self) -> bool {
        self.version == PLAYER_STATE_VERSION
            && self.highest_ladder_tier >= ladder_tier_for_points(self.ladder_points)
            && self.featured_frame_tier <= self.highest_ladder_tier
    }

    fn require_schema(&self) -> Result<()> {
        require!(self.schema_valid(), ErrorCode::InvalidVersion);
        Ok(())
    }

    #[doc = " Allocate the next monotonic Arcade run id."]
    fn allocate_run_id(&mut self, run_id: u64) -> Result<()> {
        require!(self.next_run_id == run_id, ErrorCode::InvalidRunId);
        self.next_run_id = self
            .next_run_id
            .checked_add(1)
            .ok_or(ErrorCode::ArithmeticOverflow)?;
        Ok(())
    }

    pub fn reserve_arcade_run(
        &mut self,
        run_id: u64,
        daily: Pubkey,
        deadline_at: i64,
    ) -> Result<()> {
        self.require_schema()?;
        require!(
            daily != Pubkey::default() && deadline_at > 0,
            ErrorCode::InvalidState
        );
        require!(self.active_run_id == 0, ErrorCode::ActiveRunExists);
        self.allocate_run_id(run_id)?;
        self.active_run_id = run_id;
        self.active_run_daily = daily;
        self.active_run_deadline_at = deadline_at;
        Ok(())
    }

    pub fn arcade_reservation_matches(&self, run_id: u64, daily: Pubkey, deadline_at: i64) -> bool {
        self.version == PLAYER_STATE_VERSION
            && self.active_run_id == run_id
            && self.active_run_daily == daily
            && self.active_run_deadline_at == deadline_at
    }

    fn clear_arcade_slot(&mut self) {
        self.active_run_id = 0;
        self.active_run_daily = Pubkey::default();
        self.active_run_deadline_at = 0;
    }

    #[doc = " Releases only the exact Arcade run pinned in durable state while its"]
    #[doc = " terminal ActiveRun is atomically consumed and closed on the base layer."]
    pub fn release_arcade_run(&mut self, run_id: u64) -> Result<()> {
        self.require_schema()?;
        require!(self.active_run_id == run_id, ErrorCode::InvalidRunId);
        self.clear_arcade_slot();
        Ok(())
    }

    pub fn expire_arcade_run(&mut self, run_id: u64) -> Result<()> {
        self.require_schema()?;
        require!(self.orphan_run_id == 0, ErrorCode::ActiveRunExists);
        self.release_arcade_run(run_id)?;
        self.orphan_run_id = run_id;
        Ok(())
    }

    pub fn release_orphan(&mut self, run_id: u64) -> Result<()> {
        self.require_schema()?;
        require!(self.orphan_run_id == run_id, ErrorCode::InvalidRunId);
        self.orphan_run_id = 0;
        Ok(())
    }

    #[doc = " Self-attested cosmetic progress; only per-level maxima are stored."]
    pub fn merge_campaign_stars(&mut self, submitted: [u8; CAMPAIGN_STAR_BYTES]) {
        let mut progress = zkube_core::CampaignStars::from_packed(self.campaign_stars);
        progress.merge(zkube_core::CampaignStars::from_packed(submitted));
        self.campaign_stars = progress.packed();
    }

    pub fn emblem_unlocked(&self, emblem_id: u8) -> bool {
        zkube_core::CampaignStars::from_packed(self.campaign_stars).emblem_unlocked(emblem_id)
    }

    #[doc = " Spend one prepaid Kredit and advance the entry streak."]
    #[doc = ""]
    #[doc = " The streak counts consecutive days carrying at least one paid entry, so"]
    #[doc = " a second entry on the same day leaves it untouched, the day after"]
    #[doc = " extends it, and any longer gap restarts it at one."]
    pub fn record_paid_entry(&mut self, day_id: u32) -> Result<()> {
        self.require_schema()?;
        self.kredit_balance = self
            .kredit_balance
            .checked_sub(1)
            .ok_or(ErrorCode::InsufficientKredits)?;
        if day_id != self.last_entry_day_id {
            let extends =
                self.entry_streak_days > 0 && day_id == self.last_entry_day_id.saturating_add(1);
            self.entry_streak_days = if extends {
                self.entry_streak_days.saturating_add(1)
            } else {
                1
            };
            self.last_entry_day_id = day_id;
        }
        Ok(())
    }

    pub fn record_kredit_purchase(&mut self, count: u64) -> Result<()> {
        self.require_schema()?;
        require!(count > 0, ErrorCode::InvalidState);
        self.kredit_balance = self
            .kredit_balance
            .checked_add(count)
            .ok_or(ErrorCode::ArithmeticOverflow)?;
        Ok(())
    }

    #[doc = " Raise the lifetime best score. A max is idempotent, so replaying a"]
    #[doc = " result can never inflate it."]
    pub fn record_best_daily_score(&mut self, score: u32) -> Result<()> {
        self.require_schema()?;
        self.best_daily_score = self.best_daily_score.max(score);
        Ok(())
    }

    #[doc = " Credit one ladder award and return the amount added. The entry streak is"]
    #[doc = " visible attendance metadata and does not alter points."]
    pub fn record_ladder_points(&mut self, points: u32) -> Result<u32> {
        self.require_schema()?;
        self.ladder_points = self
            .ladder_points
            .checked_add(u64::from(points))
            .ok_or(ErrorCode::ArithmeticOverflow)?;
        self.highest_ladder_tier = self
            .highest_ladder_tier
            .max(ladder_tier_for_points(self.ladder_points));
        Ok(points)
    }

    #[doc = " The Daily record for one board."]
    pub fn daily_record_mut(&mut self, board: DailyBoardKind) -> &mut CompetitionRecord {
        match board {
            DailyBoardKind::Score => &mut self.score_record,
            DailyBoardKind::Theme => &mut self.theme_record,
        }
    }
}

pub use zkube_core::ladder_tier_for_points;

#[derive(
    AnchorSerialize, AnchorDeserialize, Clone, Copy, Debug, Default, InitSpace, PartialEq, Eq,
)]
pub struct CompetitionRecord {
    #[doc = " Zero means no payout-bearing Daily rank."]
    pub best_prize_rank: u16,
    pub wins: u32,
    pub rewards_lamports: u64,
}

impl CompetitionRecord {
    pub fn record_prize(&mut self, rank: u16, reward_lamports: u64) -> Result<()> {
        require!(rank > 0 && reward_lamports > 0, ErrorCode::NoPrize);
        self.best_prize_rank = if self.best_prize_rank == 0 {
            rank
        } else {
            self.best_prize_rank.min(rank)
        };
        if rank == 1 {
            self.wins = self.wins.saturating_add(1);
        }
        self.rewards_lamports = self
            .rewards_lamports
            .checked_add(reward_lamports)
            .ok_or(ErrorCode::ArithmeticOverflow)?;
        Ok(())
    }
}

#[derive(
    AnchorSerialize, AnchorDeserialize, Clone, Copy, Debug, Default, InitSpace, PartialEq, Eq,
)]
pub struct GuardianSnapshot {
    pub bonus: u8,
    pub trigger: u8,
    pub threshold: u16,
}

impl GuardianSnapshot {
    pub fn to_core(self) -> Result<zkube_core::Guardian> {
        let bonus = zkube_core::Bonus::from_tag(self.bonus).ok_or(ErrorCode::InvalidState)?;
        Ok(zkube_core::Guardian {
            bonus,
            trigger: self.trigger,
            threshold: self.threshold,
        })
    }
}

#[derive(AnchorSerialize, AnchorDeserialize, Clone, Copy, Debug, Default, InitSpace)]
pub struct RealmRuleSnapshot {
    pub guardian: GuardianSnapshot,
    pub starting_rows: u8,
}

impl RealmRuleSnapshot {
    pub fn from_core(realm: zkube_core::RealmRules) -> Self {
        Self {
            guardian: GuardianSnapshot {
                bonus: realm.guardian.bonus.tag(),
                trigger: realm.guardian.trigger,
                threshold: realm.guardian.threshold,
            },
            starting_rows: realm.starting_height,
        }
    }
}

#[account]
#[derive(InitSpace)]
pub struct ActiveRun {
    pub version: u8,
    pub owner: Pubkey,
    #[doc = " Original signer that funded this account and receives its rent back."]
    pub rent_payer: Pubkey,
    pub daily_challenge: Pubkey,
    pub run_id: u64,
    pub lifecycle: RunLifecycle,
    #[doc = " Explicit caller-selected terminal resolution. Automatic completion or"]
    #[doc = " exhaustion keeps this empty."]
    pub finish_reason: Option<RunFinishReason>,
    pub rules_hash: [u8; 32],
    #[doc = " Ranked actions and VRF callbacks are rejected at this immutable cutoff."]
    pub deadline_at: i64,
    pub map_id: u8,
    pub rules: RealmRuleSnapshot,
    pub grid: [u8; 80],
    pub next_row: [u8; 8],
    pub has_next_row: bool,
    pub score: u32,
    #[doc = " Arena leaderboard score: pressure-scaled triangular action points."]
    pub daily_score: u32,
    #[doc = " Uncapped shared-kind increments attributable only to the Daily theme."]
    pub objective_total: u64,
    pub pressure_score: u32,
    pub daily_theme: DailyThemeSnapshot,
    pub action_counter: u32,
    pub moves: u16,
    #[doc = " Saturating count of player moves that cleared at least two lines."]
    pub combo_counter: u8,
    pub max_combo: u8,
    #[doc = " Consecutive player moves that each clear at least one line."]
    pub streak: u8,
    #[doc = " Guardian trigger events produced across the run, before inventory caps."]
    pub charges_earned: u8,
    pub level_lines_cleared: u16,
    pub bonus_charges: u8,
    #[doc = " Held preview replacements; every run starts with one."]
    pub reroll_charges: u8,
    #[doc = " VRF requests issued for this run so far; the next request takes this number."]
    pub vrf_request_counter: u32,
    pub pending_vrf_counter: u32,
    #[doc = " Domain-separated rolling commitment over rules, VRF rows, and actions."]
    pub replay_hash: [u8; 32],
    pub finished_at: i64,
    pub bump: u8,
}

impl Default for ActiveRun {
    fn default() -> Self {
        Self {
            version: 0,
            owner: Pubkey::default(),
            rent_payer: Pubkey::default(),
            daily_challenge: Pubkey::default(),
            run_id: 0,
            lifecycle: RunLifecycle::default(),
            finish_reason: None,
            rules_hash: [0; 32],
            deadline_at: 0,
            map_id: 0,
            rules: RealmRuleSnapshot::default(),
            grid: [0; 80],
            next_row: [0; 8],
            has_next_row: false,
            score: 0,
            daily_score: 0,
            objective_total: 0,
            pressure_score: 0,
            daily_theme: DailyThemeSnapshot::default(),
            action_counter: 0,
            moves: 0,
            combo_counter: 0,
            max_combo: 0,
            streak: 0,
            charges_earned: 0,
            level_lines_cleared: 0,
            bonus_charges: 0,
            reroll_charges: 0,
            vrf_request_counter: 0,
            pending_vrf_counter: 0,
            replay_hash: [0; 32],
            finished_at: 0,
            bump: 0,
        }
    }
}

#[derive(
    AnchorSerialize, AnchorDeserialize, Clone, Copy, Debug, Default, InitSpace, PartialEq, Eq,
)]
pub enum RunLifecycle {
    #[default]
    Prepared,
    Delegated,
    AwaitingVrf,
    Playing,
    Finished,
}

#[derive(AnchorSerialize, AnchorDeserialize, Clone, Copy, Debug, InitSpace, PartialEq, Eq)]
pub enum RunFinishReason {
    Abandon,
    Deadline,
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn arcade_reservation_and_orphan_share_one_monotonic_run_sequence() {
        let mut player = PlayerState::initialize(Pubkey::new_unique(), 1);
        let daily = Pubkey::new_unique();
        player.reserve_arcade_run(1, daily, 1_000).unwrap();
        assert_eq!(player.next_run_id, 2);
        assert!(player.reserve_arcade_run(2, daily, 1_000).is_err());
        assert!(player.release_arcade_run(2).is_err());
        player.expire_arcade_run(1).unwrap();
        assert_eq!(player.orphan_run_id, 1);
        player.reserve_arcade_run(2, daily, 1_000).unwrap();
        assert!(player.expire_arcade_run(2).is_err());
        player.release_orphan(1).unwrap();
        assert!(player.release_orphan(1).is_err());
        player.expire_arcade_run(2).unwrap();
        player.release_orphan(2).unwrap();
        player.reserve_arcade_run(3, daily, 1_000).unwrap();
        player.release_arcade_run(3).unwrap();
        assert_eq!(player.next_run_id, 4);
    }

    #[test]
    fn campaign_stars_merge_per_level_maximum_and_never_decrease() {
        let bytes = |player: &PlayerState| {
            let mut encoded = Vec::new();
            player.try_serialize(&mut encoded).unwrap();
            encoded
        };
        let mut player = PlayerState::initialize(Pubkey::new_unique(), 9);
        player.campaign_stars = [0b11_10_01_00; CAMPAIGN_STAR_BYTES];
        player.kredit_balance = 25;
        let original = bytes(&player);
        player.merge_campaign_stars([0b00_01_10_11; CAMPAIGN_STAR_BYTES]);
        assert_eq!(player.campaign_stars, [0b11_10_10_11; CAMPAIGN_STAR_BYTES]);
        let merged = bytes(&player);
        player.merge_campaign_stars([0b00_01_10_11; CAMPAIGN_STAR_BYTES]);
        player.merge_campaign_stars([0; CAMPAIGN_STAR_BYTES]);
        assert_eq!(bytes(&player), merged);
        player.campaign_stars = [0b11_10_01_00; CAMPAIGN_STAR_BYTES];
        assert_eq!(bytes(&player), original);
    }

    #[test]
    fn ladder_points_accumulate_and_promote() {
        let mut player = PlayerState::initialize(Pubkey::new_unique(), 1);
        assert_eq!(player.record_ladder_points(1_499).unwrap(), 1_499);
        assert_eq!(player.ladder_points, 1_499);
        assert_eq!(player.highest_ladder_tier, 0);
        player.record_ladder_points(1).unwrap();
        assert_eq!(player.highest_ladder_tier, 1);
        assert!(player.schema_valid());
        player.ladder_points = 750;
        assert!(player.schema_valid());
        player.ladder_points = 1_500;
        player.highest_ladder_tier = 0;
        assert!(!player.schema_valid());
    }

    #[test]
    fn the_visible_streak_does_not_change_ladder_awards() {
        let mut player = PlayerState::initialize(Pubkey::new_unique(), 1);
        player.record_kredit_purchase(40).unwrap();
        for day in 0..40 {
            player.record_paid_entry(20_000 + day).unwrap();
        }
        assert_eq!(player.entry_streak_days, 40);
        assert_eq!(player.record_ladder_points(200).unwrap(), 200);
        assert_eq!(player.ladder_points, 200);
    }

    #[test]
    fn kredit_purchase_and_spend_preserve_entry_counting() {
        let mut player = PlayerState::initialize(Pubkey::new_unique(), 1);
        player.record_kredit_purchase(3).unwrap();
        assert_eq!(player.kredit_balance, 3);

        player.record_paid_entry(20_000).unwrap();
        assert_eq!(player.kredit_balance, 2);
        player.kredit_balance = 0;
        assert!(player.record_paid_entry(20_000).is_err());
    }

    #[test]
    fn a_streak_counts_days_rather_than_entries() {
        let mut player = PlayerState::initialize(Pubkey::new_unique(), 1);
        player.record_kredit_purchase(10).unwrap();

        player.record_paid_entry(20_000).unwrap();
        assert_eq!(player.entry_streak_days, 1);
        player.record_paid_entry(20_000).unwrap();
        assert_eq!(player.entry_streak_days, 1);
        player.record_paid_entry(20_001).unwrap();
        assert_eq!(player.entry_streak_days, 2);
        player.record_paid_entry(20_002).unwrap();
        assert_eq!(player.entry_streak_days, 3);
    }

    #[test]
    fn a_missed_day_restarts_the_streak_at_one() {
        let mut player = PlayerState::initialize(Pubkey::new_unique(), 1);
        player.record_kredit_purchase(10).unwrap();
        player.record_paid_entry(20_000).unwrap();
        player.record_paid_entry(20_001).unwrap();
        assert_eq!(player.entry_streak_days, 2);
        player.record_paid_entry(20_003).unwrap();
        assert_eq!(player.entry_streak_days, 1);
        assert_eq!(player.last_entry_day_id, 20_003);
    }

    #[test]
    fn a_broken_streak_remains_visible_without_changing_points() {
        let mut player = PlayerState::initialize(Pubkey::new_unique(), 1);
        player.record_kredit_purchase(10).unwrap();
        player.record_paid_entry(20_000).unwrap();
        player.record_paid_entry(20_001).unwrap();
        assert_eq!(player.record_ladder_points(100).unwrap(), 100);
        player.record_paid_entry(20_010).unwrap();
        assert_eq!(player.entry_streak_days, 1);
        assert_eq!(player.record_ladder_points(100).unwrap(), 100);
    }

    #[test]
    fn a_personal_best_only_rises() {
        let mut player = PlayerState::initialize(Pubkey::new_unique(), 1);
        player.record_best_daily_score(1_200).unwrap();
        assert_eq!(player.best_daily_score, 1_200);
        player.record_best_daily_score(400).unwrap();
        assert_eq!(player.best_daily_score, 1_200);
        player.record_best_daily_score(5_000).unwrap();
        assert_eq!(player.best_daily_score, 5_000);
    }

    #[test]
    fn target_accounts_fit_normal_solana_account_limits() {
        let sizes = std::hint::black_box([
            ProtocolConfig::INIT_SPACE,
            PlayerState::INIT_SPACE,
            ActiveRun::INIT_SPACE,
        ]);
        assert!(sizes.into_iter().all(|size| size < 10_240));
        assert_eq!(8 + ProtocolConfig::INIT_SPACE, 155);
        assert_eq!(8 + std::hint::black_box(PlayerState::INIT_SPACE), 188);
        assert_eq!(8 + ActiveRun::INIT_SPACE, 336);
    }

    #[test]
    fn competition_record_counts_only_prize_results() {
        let mut record = CompetitionRecord::default();
        assert!(record.record_prize(0, 1).is_err());
        assert!(record.record_prize(1, 0).is_err());
        record.record_prize(3, 12_000_000).unwrap();
        record.record_prize(1, 20_000_000).unwrap();
        record.record_prize(5, 5_000_000).unwrap();
        assert_eq!(record.best_prize_rank, 1);
        assert_eq!(record.wins, 1);
        assert_eq!(record.rewards_lamports, 37_000_000);
    }
}
