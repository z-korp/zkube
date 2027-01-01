#![no_std]
#![forbid(unsafe_code)]


#[cfg(test)]
extern crate std;

#[cfg(test)]
mod golden_rules {
    use crate::*;
    include!("golden_rules.rs");
}

#[cfg(test)]
mod golden_run;

mod campaign;
mod daily_content;
mod economics;
#[allow(clippy::pedantic)]
mod grid;
mod hash;
mod ladder;
#[allow(clippy::missing_errors_doc)]
mod payouts;
#[allow(clippy::missing_errors_doc)]
mod periods;
mod presentation;
#[allow(clippy::pedantic)]
mod randomness;
mod replay;
#[allow(clippy::pedantic)]
mod rules;
mod simulation;
include!("tier_weights.generated.rs");
include!("realm_rules.generated.rs");

pub const CATALOG_VERSION: u32 = 4;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct RealmRules {
    pub guardian: Guardian,
    pub starting_height: u8,
}

pub const CAMPAIGN_TARGET_LADDER: [u16; CAMPAIGN_LEVELS_PER_MAP] =
    [10, 14, 18, 22, 27, 32, 37, 42, 46, 50];
pub const MOVES_PER_POINT: [u16; TIER_BLOCK_WEIGHTS.len()] = [16, 15, 14, 13, 12, 11, 10, 9];

#[must_use]
pub const fn campaign_move_budget(level: u8, tier: u8) -> Option<u16> {
    if level == 0
        || level as usize > CAMPAIGN_TARGET_LADDER.len()
        || tier as usize >= MOVES_PER_POINT.len()
    {
        return None;
    }
    let mut level_index = level as usize - 1;
    let mut tier_index = tier as usize;
    let mut budget = 0;
    loop {
        let scaled = CAMPAIGN_TARGET_LADDER[level_index] * MOVES_PER_POINT[tier_index];
        if scaled > budget {
            budget = scaled;
        }
        if level_index == 0 || tier_index == 0 {
            return Some(budget.div_ceil(10));
        }
        level_index -= 1;
        tier_index -= 1;
    }
}

pub const ARENA_BOARD_CAPACITY: usize = 1_536;

pub const ARENA_DAILY_PLAYER_CAPACITY: u32 = 262_144;

pub const FINALIZATION_BASE_UNITS: u64 = 80_000;
pub const FINALIZATION_ROW_UNITS: u64 = 240;

#[must_use]
pub const fn finalization_worst_case_units(retained_rows: u32) -> u64 {
    FINALIZATION_BASE_UNITS + FINALIZATION_ROW_UNITS * retained_rows as u64
}

pub const FINALIZATION_FOLLOWING_RESERVE_UNITS: u64 = 400_000;

pub const TRANSACTION_COMPUTE_UNITS: u64 = 1_400_000;

pub const PROTOCOL_ACCOUNT_VERSION: u8 = 8;
pub const PLAYER_STATE_ACCOUNT_VERSION: u8 = 4;
pub const ARCADE_DAILY_RESULT_HASH_DOMAIN: &str = "zkube-arcade-daily-result-v5";
pub const CORE_VERSION: &str = env!("CARGO_PKG_VERSION");

pub use campaign::{
    CAMPAIGN_EMBLEM_COUNT, CAMPAIGN_LEVELS_PER_MAP, CAMPAIGN_MAP_COUNT, CAMPAIGN_STAR_BYTES,
    CAMPAIGN_TOTAL_LEVELS, CampaignStars, CampaignStarsError, EMBLEM_AUTO, EMBLEM_FIRST_GUARDIAN,
    EMBLEM_REALM_CONQUEROR, EMBLEM_WORLD_PERFECT,
};

pub use daily_content::{
    DAILY_PAIR_COUNT, DAILY_THEMES, DailyTheme, daily_pair, daily_pair_index, daily_pair_with,
    decode_daily_pair,
};

pub use economics::{
    ARENA_ENTRY_LAMPORTS, ENTRY_DAILY_LAMPORTS, ENTRY_OPERATOR_LAMPORTS, EntrySplit,
    EntrySplitError, split_arena_entry,
};

pub(crate) use grid::GRID_CELLS;
pub use grid::{Bonus, GRID_HEIGHT, GRID_WIDTH, Grid, GridError, Row};
pub use hash::{Sha256Provider, SoftwareSha256};

pub use ladder::{
    LADDER_QUALIFY_POINTS, LadderError, ladder_points, ladder_tier_floor, ladder_tier_for_points,
};

pub use payouts::{
    BoardWidth, DailyBoardPools, PayoutError, PayoutPlan, SOL_PAYOUT_UNIT_LAMPORTS, board_width,
    compare_board_entries, daily_board_pools, payout_for_rank, rank_weighted_payouts,
    sum_rank_payouts,
};

pub use periods::{
    DAILY_REWARD_CLAIM_WINDOW_SECONDS, DAILY_RUN_CLOSE_OFFSET, DAY_START_OFFSET, PeriodError,
    RUN_RECOVERY_SECONDS, SECONDS_PER_DAY, daily_is_scheduled, daily_window, day_id_at,
};

pub use presentation::{NoPresentation, PresentationEvent, PresentationObserver};

pub use randomness::{
    BlockWeights, ContinuationLayout, OpeningLayout, RandomnessError, local_row_randomness,
    opening_from_vrf, row_from_vrf, sha256v_with,
};
pub(crate) use randomness::{
    MAX_OPENING_HEIGHT, MIN_OPENING_HEIGHT, continuation_from_vrf_with, opening_from_vrf_with,
    reroll_row_from_vrf_with, row_from_vrf_with,
};
pub use replay::{
    CanonicalEventBytes, ChainDomain, ChallengeId, PlayerId, ReplayCommitment, ReplayEvent,
    RulesHash, derive_player_id_with,
};

pub(crate) use rules::bonus_trigger_threshold_is_valid;
pub use rules::{
    BONUS_CHARGE_CAP, Constraint, ConstraintClass, ConstraintKind, Guardian, MoveReport, RunEngine,
    RunError, RunPhase, StarRules,
};
pub use simulation::{
    CANONICAL_RUN_RULES_LEN, CanonicalRunRulesBytes, DAILY_MAX_MOVES,
    PRESSURE_MULTIPLIER_BASE_PERCENT, PRESSURE_MULTIPLIER_STEP_PERCENT, PRESSURE_STEP, Run,
    RunConfig, RunEndReason, RunRules, RunTransitionError, TierPolicy, daily_rules_hash,
    daily_rules_hash_with, pressure_multiplier_percent,
};
