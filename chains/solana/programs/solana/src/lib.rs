
pub mod error;
pub mod instructions;
pub mod state;

use anchor_lang::prelude::*;
use ephemeral_rollups_sdk::anchor::ephemeral;
pub use instructions::*;
pub use state::*;

declare_id!("Eh5cGw4oLBvegnvnitqZpqdyNBzLkzbQGBKDb7MadPZx");

#[ephemeral]
#[program]
pub mod solana {
    use super::*;

    pub fn initialize_protocol(
        ctx: Context<InitializeProtocol>,
        args: InitializeProtocolArgs,
    ) -> Result<()> {
        instructions::content_instructions::handler_initialize_protocol(ctx, args)
    }

    pub fn initialize_player(ctx: Context<InitializePlayer>) -> Result<()> {
        instructions::content_instructions::handler_initialize_player(ctx)
    }

    pub fn set_featured_emblem(
        ctx: Context<SetFeaturedEmblem>,
        emblem_id: u8,
        frame_tier: u8,
    ) -> Result<()> {
        instructions::profile_instructions::handler_set_featured_emblem(ctx, emblem_id, frame_tier)
    }

    pub fn record_campaign_stars(
        ctx: Context<SetFeaturedEmblem>,
        stars: [u8; CAMPAIGN_STAR_BYTES],
    ) -> Result<()> {
        instructions::profile_instructions::handler_record_campaign_stars(ctx, stars)
    }

    pub fn prepare_arena_daily(ctx: Context<PrepareArenaDaily>, day_id: u32) -> Result<()> {
        instructions::arcade_instructions::handler_prepare_arena_daily(ctx, day_id)
    }

    pub fn deposit_arena_daily(ctx: Context<DepositArenaDaily>, lamports: u64) -> Result<()> {
        instructions::arcade_instructions::handler_deposit_arena_daily(ctx, lamports)
    }

    pub fn purchase_kredits(ctx: Context<PurchaseKredits>, kredit_count: u32) -> Result<()> {
        instructions::arcade_instructions::handler_purchase_kredits(ctx, kredit_count)
    }

    pub fn enter_arena<'info>(ctx: Context<'info, EnterArena<'info>>, run_id: u64) -> Result<()> {
        instructions::arcade_instructions::handler_enter_arena(ctx, run_id)
    }

    pub fn consume_arena_run(ctx: Context<ConsumeArenaRun>) -> Result<()> {
        instructions::arcade_instructions::handler_consume_arena_run(ctx)
    }

    pub fn finalize_arena_daily(
        ctx: Context<FinalizeArenaDaily>,
        day_id: u32,
        following_day: u32,
    ) -> Result<()> {
        instructions::arcade_instructions::handler_finalize_arena_daily(ctx, day_id, following_day)
    }

    pub fn claim_daily_prize(
        ctx: Context<ClaimDailyPrize>,
        day_id: u32,
        board: DailyBoardKind,
        position: u32,
    ) -> Result<()> {
        instructions::arcade_instructions::handler_claim_daily_prize(ctx, day_id, board, position)
    }

    pub fn close_arena_player(ctx: Context<CloseArenaPlayer>) -> Result<()> {
        instructions::arcade_instructions::handler_close_arena_player(ctx)
    }

    pub fn close_arena_daily(ctx: Context<CloseArenaDaily>) -> Result<()> {
        instructions::arcade_instructions::handler_close_arena_daily(ctx)
    }

    pub fn set_protocol_pause(ctx: Context<SetProtocolPause>, paused: bool) -> Result<()> {
        instructions::governance_instructions::handler_set_protocol_pause(ctx, paused)
    }

    pub fn set_arena_suspension(
        ctx: Context<SetArenaSuspension>,
        suspended_until_day: u32,
    ) -> Result<()> {
        instructions::governance_instructions::handler_set_arena_suspension(
            ctx,
            suspended_until_day,
        )
    }

    pub fn delegate_active_run(ctx: Context<DelegateActiveRun>) -> Result<()> {
        instructions::run_lifecycle::handler_delegate_active_run(ctx)
    }

    pub fn request_vrf(ctx: Context<RunVrf>, client_seed: [u8; 32]) -> Result<()> {
        instructions::run_lifecycle::handler_request_vrf(ctx, client_seed)
    }

    pub fn fulfill_row_vrf(
        ctx: Context<FulfillRowVrf>,
        randomness: [u8; 32],
        expected_request_counter: u32,
    ) -> Result<()> {
        instructions::run_lifecycle::handler_fulfill_row_vrf(
            ctx,
            randomness,
            expected_request_counter,
        )
    }

    pub fn play_move(
        ctx: Context<RunVrf>,
        expected_action: u32,
        expected_move: u16,
        row: u8,
        start: u8,
        destination: u8,
        client_seed: [u8; 32],
    ) -> Result<()> {
        instructions::run_lifecycle::handler_play_move(
            ctx,
            expected_action,
            expected_move,
            row,
            start,
            destination,
            client_seed,
        )
    }

    pub fn apply_bonus(
        ctx: Context<RunVrf>,
        expected_action: u32,
        row: u8,
        column: u8,
        client_seed: [u8; 32],
    ) -> Result<()> {
        instructions::run_lifecycle::handler_apply_bonus(
            ctx,
            expected_action,
            row,
            column,
            client_seed,
        )
    }

    pub fn request_reroll(
        ctx: Context<RunVrf>,
        expected_action: u32,
        client_seed: [u8; 32],
    ) -> Result<()> {
        instructions::run_lifecycle::handler_request_reroll(ctx, expected_action, client_seed)
    }

    pub fn finish_run(ctx: Context<FinishRun>, reason: RunFinishReason) -> Result<()> {
        instructions::run_lifecycle::handler_finish_run(ctx, reason)
    }

    pub fn commit_run(ctx: Context<CommitRun>) -> Result<()> {
        instructions::run_lifecycle::handler_commit_run(ctx)
    }
}
