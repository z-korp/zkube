
use anchor_lang::prelude::*;
use anchor_lang::system_program as anchor_system_program;
use session_keys::SessionTokenV2;

use crate::error::ErrorCode;
use crate::instructions::player_authorization::require_player_authorization;
use crate::state::arcade::{CreditVault, CREDIT_VAULT_SEED};
use crate::state::protocol::*;

#[derive(AnchorSerialize, AnchorDeserialize, Clone)]
pub struct InitializeProtocolArgs {
    pub team_destination: Pubkey,
    pub replay_domain: [u8; 32],
}

#[derive(Accounts)]
#[instruction(args: InitializeProtocolArgs)]
pub struct InitializeProtocol<'info> {
    #[account(
        init,
        payer = authority,
        space = 8 + ProtocolConfig::INIT_SPACE,
        seeds = [PROTOCOL_CONFIG_SEED],
        bump
    )]
    pub protocol: Box<Account<'info, ProtocolConfig>>,
    #[account(init, payer = authority, space = 8 + CreditVault::INIT_SPACE, seeds = [CREDIT_VAULT_SEED], bump)]
    pub credit_vault: Box<Account<'info, CreditVault>>,
    #[doc = " CHECK: Native-SOL team recipient pinned in protocol state."]
    #[account(
        address = args.team_destination,
        owner = anchor_system_program::ID @ ErrorCode::InvalidOwner,
        constraint = team_destination.data_is_empty() @ ErrorCode::InvalidOwner
    )]
    pub team_destination: UncheckedAccount<'info>,
    #[doc = " Governance authority chosen by the upgrade authority; pays both rents."]
    #[account(mut)]
    pub authority: Signer<'info>,
    #[doc = " Only the program's upgrade authority may bootstrap its protocol."]
    pub upgrade_authority: Signer<'info>,
    #[doc = " CHECK: This program's own executable account, read in the handler."]
    #[account(address = crate::ID @ ErrorCode::Unauthorized)]
    pub program: UncheckedAccount<'info>,
    #[doc = " CHECK: The loader's ProgramData for this program, read in the handler."]
    pub program_data: UncheckedAccount<'info>,
    pub system_program: Program<'info, System>,
}

pub fn handler_initialize_protocol(
    ctx: Context<InitializeProtocol>,
    args: InitializeProtocolArgs,
) -> Result<()> {
    require_upgrade_authority(
        &ctx.accounts.program,
        &ctx.accounts.program_data,
        ctx.accounts.upgrade_authority.key,
    )?;
    require!(args.replay_domain != [0; 32], ErrorCode::InvalidState);
    validate_team_destination(args.team_destination)?;
    let protocol = &mut ctx.accounts.protocol;
    protocol.version = ACCOUNT_VERSION;
    protocol.authority = ctx.accounts.authority.key();
    protocol.team_destination = args.team_destination;
    protocol.replay_domain = args.replay_domain;
    protocol.paused = true;
    protocol.bump = ctx.bumps.protocol;
    protocol.suspended_until_day = 0;
    protocol.launch_day_id = 0;
    protocol.last_daily_id = 0;
    protocol.daily_root = [0; 32];
    ctx.accounts.credit_vault.set_inner(CreditVault {
        version: ACCOUNT_VERSION,
        protocol: protocol.key(),
        available_prize_lamports: 0,
        bump: ctx.bumps.credit_vault,
    });
    Ok(())
}

#[doc = " Reads the upgradeable loader's two fixed layouts directly: the program"]
#[doc = " account names its ProgramData (tag 2, address), and ProgramData carries the"]
#[doc = " upgrade authority (tag 3, slot, optional address)."]
fn require_upgrade_authority(
    program: &AccountInfo<'_>,
    program_data: &AccountInfo<'_>,
    signer: &Pubkey,
) -> Result<()> {
    let loader = anchor_lang::solana_program::bpf_loader_upgradeable::ID;
    let program_bytes = program.try_borrow_data()?;
    let data = program_data.try_borrow_data()?;
    require!(
        *program.owner == loader
            && program.executable
            && program_bytes.len() >= 36
            && program_bytes[..4] == 2u32.to_le_bytes()
            && program_bytes[4..36] == program_data.key.to_bytes()
            && *program_data.owner == loader
            && data.len() >= 45
            && data[..4] == 3u32.to_le_bytes()
            && data[12] == 1
            && data[13..45] == signer.to_bytes(),
        ErrorCode::Unauthorized
    );
    Ok(())
}

pub(crate) fn validate_team_destination(destination: Pubkey) -> Result<()> {
    require_keys_neq!(destination, Pubkey::default(), ErrorCode::InvalidOwner);
    Ok(())
}

#[derive(Accounts)]
pub struct InitializePlayer<'info> {
    #[account(
        init_if_needed,
        payer = payer,
        space = 8 + PlayerState::INIT_SPACE,
        seeds = [PLAYER_STATE_SEED, owner_authority.key().as_ref()],
        bump
    )]
    pub player_state: Box<Account<'info, PlayerState>>,
    #[account(mut)]
    pub payer: Signer<'info>,
    #[doc = " CHECK: Immutable durable player identity used for the player PDAs."]
    pub owner_authority: UncheckedAccount<'info>,
    pub session_token: Option<Account<'info, SessionTokenV2>>,
    pub actor: Signer<'info>,
    pub system_program: Program<'info, System>,
}

pub fn handler_initialize_player(ctx: Context<InitializePlayer>) -> Result<()> {
    let owner = ctx.accounts.owner_authority.key();
    require_player_authorization(
        owner,
        ctx.accounts.actor.key(),
        ctx.accounts.session_token.as_ref(),
    )?;
    let player = &mut ctx.accounts.player_state;
    if player.version == 0 {
        player.set_inner(PlayerState::initialize(owner, ctx.bumps.player_state));
    } else {
        require!(
            player.owner == owner && player.schema_valid(),
            ErrorCode::InvalidVersion
        );
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn team_destination_must_be_nonzero() {
        assert!(validate_team_destination(Pubkey::default()).is_err());
        assert!(validate_team_destination(Pubkey::new_unique()).is_ok());
    }
}
