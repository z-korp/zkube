#![cfg(feature = "sbf-tests")]

use std::io::Cursor;

use anchor_lang::prelude::{AccountDeserialize, AccountSerialize, Pubkey};
use anchor_lang::{AnchorSerialize, InstructionData, Space, ToAccountMetas};
use mollusk_svm::Mollusk;
use session_keys::SessionTokenV2;
use solana_account::Account;

use solana as zkube;
#[path = "../examples/daily_rules/hash.rs"]
mod daily_rules;
use zkube::state::arcade::*;
use zkube::state::protocol::*;

const PROGRAM_NAME: &str = "solana";
const ACCOUNT_LAMPORTS: u64 = 10_000_000;

fn mollusk() -> Mollusk {
    Mollusk::new(&zkube::ID, PROGRAM_NAME)
}

fn system_account(lamports: u64) -> Account {
    Account::new(lamports, 0, &anchor_lang::system_program::ID)
}

fn system_program_account() -> Account {
    Account {
        lamports: 1,
        data: Vec::new(),
        owner: Pubkey::from_str_const("NativeLoader1111111111111111111111111111111"),
        executable: true,
        rent_epoch: 0,
    }
}

fn executable_program_account(owner: Pubkey) -> Account {
    Account {
        lamports: 1,
        data: Vec::new(),
        owner,
        executable: true,
        rent_epoch: 0,
    }
}

fn serialized_account<T: AccountSerialize>(
    value: &T,
    space: usize,
    owner: Pubkey,
    lamports: u64,
) -> Account {
    let mut data = vec![0; space];
    value
        .try_serialize(&mut Cursor::new(&mut data[..]))
        .expect("serialize account fixture");
    Account {
        lamports,
        data,
        owner,
        executable: false,
        rent_epoch: 0,
    }
}

fn program_account<T: AccountSerialize>(value: &T, space: usize) -> Account {
    serialized_account(value, space, zkube::ID, ACCOUNT_LAMPORTS)
}

fn decode<T: AccountDeserialize>(account: &Account) -> T {
    T::try_deserialize(&mut account.data.as_slice()).expect("decode resulting account")
}

fn daily_map_rule_fixture() -> RealmRuleSnapshot {
    RealmRuleSnapshot {
        guardian: GuardianSnapshot {
            bonus: 1,
            trigger: 1,
            threshold: 10,
        },
        starting_rows: 4,
    }
}

fn resulting_account<'a>(
    result: &'a mollusk_svm::result::InstructionResult,
    key: &Pubkey,
) -> &'a Account {
    &result
        .resulting_accounts
        .iter()
        .find(|(address, _)| address == key)
        .expect("resulting account")
        .1
}

fn protocol_fixture(
    authority: Pubkey,
    team_destination: Pubkey,
    paused: bool,
) -> (Pubkey, ProtocolConfig) {
    let (address, bump) = Pubkey::find_program_address(&[PROTOCOL_CONFIG_SEED], &zkube::ID);
    (
        address,
        ProtocolConfig {
            version: ACCOUNT_VERSION,
            authority,
            team_destination,
            replay_domain: [9; 32],
            paused,
            bump,
            launch_day_id: 32,
            last_prepared_day: 32,
            last_daily_id: 31,
            ..ProtocolConfig::default()
        },
    )
}

fn player_fixture(owner: Pubkey) -> (Pubkey, PlayerState) {
    let (address, bump) =
        Pubkey::find_program_address(&[PLAYER_STATE_SEED, owner.as_ref()], &zkube::ID);
    (address, PlayerState::initialize(owner, bump))
}

#[test]
fn record_campaign_stars_is_idempotent_and_touches_no_other_field() {
    for device in [false, true] {
        let owner = Pubkey::new_unique();
        let actor = if device { Pubkey::new_unique() } else { owner };
        let (player, mut state) = player_fixture(owner);
        state.campaign_stars = [0b11_10_01_00; CAMPAIGN_STAR_BYTES];
        state.kredit_balance = 25;
        state.next_run_id = 15;
        state.best_daily_score = 90;
        let before = program_account(&state, 8 + PlayerState::INIT_SPACE);
        let token = device.then(|| session_token_address(owner, actor));
        let mut accounts = vec![
            (player, before.clone()),
            (owner, system_account(ACCOUNT_LAMPORTS)),
            (
                zkube::ID,
                executable_program_account(Pubkey::from_str_const(
                    "BPFLoaderUpgradeab1e11111111111111111111111",
                )),
            ),
        ];
        if let Some(address) = token {
            accounts.push((actor, system_account(ACCOUNT_LAMPORTS)));
            accounts.push((
                address,
                serialized_account(
                    &SessionTokenV2 {
                        authority: owner,
                        target_program: zkube::ID,
                        session_signer: actor,
                        fee_payer: owner,
                        valid_until: 100,
                    },
                    SessionTokenV2::LEN,
                    session_keys::ID,
                    ACCOUNT_LAMPORTS,
                ),
            ));
        }
        let mut instruction = anchor_lang::solana_program::instruction::Instruction {
            program_id: zkube::ID,
            accounts: zkube::accounts::SetFeaturedEmblem {
                player_state: player,
                owner_authority: owner,
                session_token: token,
                actor,
            }
            .to_account_metas(None),
            data: zkube::instruction::RecordCampaignStars {
                stars: [0b00_01_10_11; CAMPAIGN_STAR_BYTES],
            }
            .data(),
        };
        let mut svm = mollusk();
        svm.sysvars.clock.unix_timestamp = 1;
        state.campaign_stars = [0b11_10_10_11; CAMPAIGN_STAR_BYTES];
        let expected = program_account(&state, 8 + PlayerState::INIT_SPACE);
        for _ in 0..2 {
            let result = svm.process_instruction(&instruction, &accounts);
            assert!(result.program_result.is_ok(), "{:?}", result.program_result);
            for (address, original) in &accounts {
                assert_eq!(
                    resulting_account(&result, address),
                    if *address == player {
                        &expected
                    } else {
                        original
                    }
                );
            }
            accounts
                .iter_mut()
                .find(|(address, _)| *address == player)
                .unwrap()
                .1 = expected.clone();
        }
        instruction.data = zkube::instruction::RecordCampaignStars {
            stars: [0; CAMPAIGN_STAR_BYTES],
        }
        .data();
        let result = svm.process_instruction(&instruction, &accounts);
        assert!(result.program_result.is_ok());
        assert_eq!(resulting_account(&result, &player), &expected);
        instruction.data.pop();
        let malformed = svm.process_instruction(&instruction, &accounts);
        assert!(malformed.program_result.is_err());
        assert_eq!(resulting_account(&malformed, &player), &expected);
        instruction.data = zkube::instruction::RecordCampaignStars {
            stars: [u8::MAX; CAMPAIGN_STAR_BYTES],
        }
        .data();
        if device {
            svm.sysvars.clock.unix_timestamp = 100;
        } else {
            instruction
                .accounts
                .iter_mut()
                .filter(|meta| meta.pubkey == owner)
                .for_each(|meta| meta.is_signer = false);
        }
        let unauthorized = svm.process_instruction(&instruction, &accounts);
        assert!(unauthorized.program_result.is_err());
        assert_eq!(resulting_account(&unauthorized, &player), &expected);
    }
}

#[test]
fn a_closed_run_returns_rent_to_its_payer() {
    let owner = Pubkey::new_unique();
    let payer = Pubkey::new_unique();
    let wrong = Pubkey::new_unique();
    let run_id = 1u64;
    let (daily, mut day) = daily_fixture(32, PeriodStatus::Open, false);
    day.entries_paid = 1;
    let (player, mut profile) = player_fixture(owner);
    profile
        .reserve_arcade_run(run_id, daily, day_window(day.day_id).unwrap().1)
        .unwrap();
    let (participant, participant_bump) = Pubkey::find_program_address(
        &[ARENA_PLAYER_SEED, daily.as_ref(), owner.as_ref()],
        &zkube::ID,
    );
    let mut entry = ArenaPlayer::initialize(daily, owner, payer, participant_bump);
    entry.paid_entries = 1;
    entry.active_paid_run_id = run_id;
    let (active, bump) = Pubkey::find_program_address(
        &[
            ACTIVE_RUN_SEED,
            b"active",
            owner.as_ref(),
            &run_id.to_le_bytes(),
        ],
        &zkube::ID,
    );
    let run = ActiveRun {
        version: ACCOUNT_VERSION,
        owner,
        rent_payer: payer,
        run_id,
        daily_challenge: daily,
        lifecycle: RunLifecycle::Finished,
        finished_at: day_window(day.day_id).unwrap().1,
        deadline_at: day_window(day.day_id).unwrap().1,
        bump,
        ..ActiveRun::default()
    };
    let accounts = vec![
        (
            player,
            program_account(&profile, 8 + PlayerState::INIT_SPACE),
        ),
        (daily, program_account(&day, 8 + ArenaDaily::INIT_SPACE)),
        (
            participant,
            program_account(&entry, 8 + ArenaPlayer::INIT_SPACE),
        ),
        (active, program_account(&run, 8 + ActiveRun::INIT_SPACE)),
        (payer, system_account(100)),
        (wrong, system_account(100)),
    ];
    let instruction = |rent_recipient| anchor_lang::solana_program::instruction::Instruction {
        program_id: zkube::ID,
        accounts: zkube::accounts::ConsumeArenaRun {
            player_state: player,
            arena_daily: Some(daily),
            arena_player: Some(participant),
            active_run: active,
            rent_recipient,
            score_board: None,
            theme_board: None,
        }
        .to_account_metas(None),
        data: zkube::instruction::ConsumeArenaRun {}.data(),
    };
    let rejected = mollusk().process_instruction(&instruction(wrong), &accounts);
    assert!(rejected.program_result.is_err());
    for (key, original) in &accounts {
        assert_eq!(resulting_account(&rejected, key), original);
    }
    let closed = mollusk().process_instruction(&instruction(payer), &accounts);
    assert!(closed.program_result.is_ok(), "{:?}", closed.program_result);
    assert_eq!(
        resulting_account(&closed, &payer).lamports,
        100 + ACCOUNT_LAMPORTS
    );
    assert_eq!(resulting_account(&closed, &active).lamports, 0);
    assert!(resulting_account(&closed, &active).data.is_empty());
    let updated: PlayerState = decode(resulting_account(&closed, &player));
    assert_eq!(updated.active_run_id, 0);
    assert_eq!(updated.next_run_id, run_id + 1);
    assert_eq!(updated.campaign_stars, [0; CAMPAIGN_STAR_BYTES]);
    let updated: ArenaDaily = decode(resulting_account(&closed, &daily));
    assert_eq!(updated.entries_expired, 1);
    assert_eq!(updated.entries_scored, 0);
}

fn session_token_address(owner: Pubkey, actor: Pubkey) -> Pubkey {
    Pubkey::find_program_address(
        &[
            SessionTokenV2::SEED_PREFIX.as_bytes(),
            zkube::ID.as_ref(),
            actor.as_ref(),
            owner.as_ref(),
        ],
        &session_keys::ID,
    )
    .0
}

#[test]
fn sbf_finish_run_predicates_are_exact() {
    let owner = Pubkey::new_unique();
    let caller = Pubkey::new_unique();
    let stranger = Pubkey::new_unique();
    let active_run = Pubkey::new_unique();
    let deadline_at = 1_000;
    let daily = ActiveRun {
        version: ACCOUNT_VERSION,
        owner,
        run_id: 1,
        lifecycle: RunLifecycle::Playing,
        rules: daily_map_rule_fixture(),
        deadline_at,
        ..ActiveRun::default()
    };
    let instruction = |actor: Pubkey, reason: RunFinishReason| {
        anchor_lang::solana_program::instruction::Instruction {
            program_id: zkube::ID,
            accounts: zkube::accounts::FinishRun {
                active_run,
                owner_authority: owner,
                session_token: None,
                actor,
            }
            .to_account_metas(None),
            data: zkube::instruction::FinishRun { reason }.data(),
        }
    };
    let process = |state: &ActiveRun, actor: Pubkey, reason, now| {
        let mut runtime = mollusk();
        runtime.sysvars.clock.unix_timestamp = now;
        runtime.process_instruction(
            &instruction(actor, reason),
            &[
                (
                    active_run,
                    program_account(state, 8 + ActiveRun::INIT_SPACE),
                ),
                (owner, system_account(0)),
                (actor, system_account(ACCOUNT_LAMPORTS)),
            ],
        )
    };

    assert!(
        process(&daily, caller, RunFinishReason::Deadline, deadline_at - 1)
            .program_result
            .is_err()
    );
    assert!(
        process(&daily, stranger, RunFinishReason::Abandon, deadline_at - 1)
            .program_result
            .is_err()
    );
    assert!(
        process(&daily, owner, RunFinishReason::Abandon, deadline_at)
            .program_result
            .is_err()
    );

    let first = process(&daily, caller, RunFinishReason::Deadline, deadline_at);
    assert!(first.program_result.is_ok(), "{:?}", first.program_result);
    let finished: ActiveRun = decode(resulting_account(&first, &active_run));
    assert_eq!(finished.finish_reason, Some(RunFinishReason::Deadline));
    let repeated = process(
        &finished,
        caller,
        RunFinishReason::Deadline,
        deadline_at + 1,
    );
    assert!(
        repeated.program_result.is_ok(),
        "{:?}",
        repeated.program_result
    );
}

#[test]
fn sbf_authority_deposit_rejects_zero_finalized_and_noncanonical_periods() {
    let authority = Pubkey::new_unique();
    let (protocol, protocol_state) = protocol_fixture(authority, Pubkey::new_unique(), false);
    let day_id = 32;
    let now = day_window(day_id).unwrap().0 + 1;

    for (candidate_day, status, amount) in [
        (day_id, PeriodStatus::Open, 0),
        (day_id, PeriodStatus::Finalized, 1),
        (day_id + 2, PeriodStatus::Open, 1),
    ] {
        let (daily, daily_state) = daily_fixture(candidate_day, status, true);
        let instruction = anchor_lang::solana_program::instruction::Instruction {
            program_id: zkube::ID,
            accounts: zkube::accounts::DepositArenaDaily {
                protocol,
                arena_daily: daily,
                authority,
                system_program: anchor_lang::system_program::ID,
            }
            .to_account_metas(None),
            data: zkube::instruction::DepositArenaDaily { lamports: amount }.data(),
        };
        let mut runtime = mollusk();
        runtime.sysvars.clock.unix_timestamp = now;
        let result = runtime.process_instruction(
            &instruction,
            &[
                (
                    protocol,
                    program_account(&protocol_state, 8 + ProtocolConfig::INIT_SPACE),
                ),
                (
                    daily,
                    program_account(&daily_state, 8 + ArenaDaily::INIT_SPACE),
                ),
                (authority, system_account(ACCOUNT_LAMPORTS)),
                (anchor_lang::system_program::ID, system_program_account()),
            ],
        );
        assert!(
            result.program_result.is_err(),
            "unexpectedly accepted day={candidate_day} status={status:?} amount={amount}"
        );
    }
}

fn finalized_at(day_id: u32) -> i64 {
    zkube_core::daily_window(day_id).1
}

fn board_address(daily: Pubkey, kind: DailyBoardKind) -> (Pubkey, u8) {
    Pubkey::find_program_address(&[ARENA_BOARD_SEED, daily.as_ref(), kind.seed()], &zkube::ID)
}

fn open_board(
    daily: Pubkey,
    day_id: u32,
    kind: DailyBoardKind,
    rows: &[ArenaBoardEntry],
    entrants: u32,
) -> (Pubkey, Account) {
    let (address, bump) = board_address(daily, kind);
    let header = ArenaBoard {
        version: ACCOUNT_VERSION,
        arena_daily: daily,
        day_id,
        kind,
        bump,
        ..ArenaBoard::default()
    };
    let mut data = Vec::new();
    header.try_serialize(&mut data).unwrap();
    assert_eq!(data.len(), ArenaBoard::HEADER_SIZE);
    for row in rows {
        row.serialize(&mut data).unwrap();
    }
    (
        address,
        Account {
            lamports: anchor_lang::prelude::Rent::default()
                .minimum_balance(ArenaBoard::funded_space(entrants)),
            data,
            owner: zkube::ID,
            executable: false,
            rent_epoch: 0,
        },
    )
}

fn board_rows(account: &Account, count: usize) -> Vec<ArenaBoardEntry> {
    (0..count)
        .map(|position| {
            let start = ArenaBoard::HEADER_SIZE + position * ArenaBoardEntry::INIT_SPACE;
            <ArenaBoardEntry as anchor_lang::AnchorDeserialize>::try_from_slice(
                &account.data[start..start + ArenaBoardEntry::INIT_SPACE],
            )
            .unwrap()
        })
        .collect()
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum PeriodStatus {
    Open,
    Finalized,
}

fn daily_fixture(
    day_id: u32,
    status: PeriodStatus,
    predecessor_rollover_applied: bool,
) -> (Pubkey, ArenaDaily) {
    let (address, bump) =
        Pubkey::find_program_address(&[ARENA_DAILY_SEED, &day_id.to_le_bytes()], &zkube::ID);
    (
        address,
        ArenaDaily {
            version: ACCOUNT_VERSION,
            day_id,
            predecessor_day: day_id - 1,
            predecessor_rollover_applied,
            rules_hash: [2; 32],
            finalized_at: if status == PeriodStatus::Finalized {
                finalized_at(day_id)
            } else {
                0
            },
            ledger: PoolLedger::default(),
            entries_paid: 0,
            entries_scored: 0,
            entries_expired: 0,
            unique_players: 0,
            score_qualified_players: 0,
            theme_qualified_players: 0,
            bump,
        },
    )
}

fn board_fixture(
    daily: Pubkey,
    day_id: u32,
    kind: DailyBoardKind,
    qualified_count: u32,
    pool_lamports: u64,
    entries: &[ArenaBoardEntry],
    claimed_positions: &[u32],
) -> (Pubkey, ArenaBoard, Account, BoardPayoutPlan) {
    let (address, bump) =
        Pubkey::find_program_address(&[ARENA_BOARD_SEED, daily.as_ref(), kind.seed()], &zkube::ID);
    let plan = board_payout_plan(pool_lamports, qualified_count).unwrap();
    let payout_count = usize::try_from(plan.count).unwrap();
    assert!(entries.len() >= payout_count);
    let mut board = ArenaBoard {
        version: ACCOUNT_VERSION,
        arena_daily: daily,
        day_id,
        kind,
        qualified_count,
        width_count: plan.width_count,
        payout_count: plan.count,
        denominator: plan.denominator,
        pool_lamports,
        paid_lamports: plan.paid_lamports,
        rollover_lamports: plan.rollover_lamports,
        capacity_limited: plan.capacity_limited,
        claimed_lamports: 0,
        claimed_count: u32::try_from(claimed_positions.len()).unwrap(),
        bump,
    };
    board.claimed_lamports = claimed_positions
        .iter()
        .map(|position| board.payout_for_position(*position).unwrap())
        .sum();
    let mut account = program_account(&board, ArenaBoard::account_space(plan.count).unwrap());
    for (position, entry) in entries.iter().take(payout_count).enumerate() {
        let start = ArenaBoard::HEADER_SIZE + position * ArenaBoardEntry::INIT_SPACE;
        entry
            .serialize(&mut Cursor::new(
                &mut account.data[start..start + ArenaBoardEntry::INIT_SPACE],
            ))
            .unwrap();
    }
    let mask_start = ArenaBoard::HEADER_SIZE
        + usize::try_from(plan.count).unwrap() * ArenaBoardEntry::INIT_SPACE;
    for position in claimed_positions {
        let position = usize::try_from(*position).unwrap();
        account.data[mask_start + position / 8] |= 1 << (position % 8);
    }
    (address, board, account, plan)
}

fn credit_vault_fixture(protocol: Pubkey) -> (Pubkey, CreditVault) {
    let (address, bump) = Pubkey::find_program_address(&[CREDIT_VAULT_SEED], &zkube::ID);
    (
        address,
        CreditVault {
            version: ACCOUNT_VERSION,
            protocol,
            available_prize_lamports: zkube_core::ENTRY_DAILY_LAMPORTS,

            bump,
        },
    )
}

#[test]
fn sbf_device_paid_entry_spends_a_kredit_and_resolves_both_paths() {
    let authority = Pubkey::new_unique();
    let team = Pubkey::new_unique();
    let owner = Pubkey::new_unique();
    let actor = Pubkey::new_unique();
    let (protocol, protocol_state) = protocol_fixture(authority, team, false);
    let day_id = 32;
    let (current_daily, current_daily_state) = daily_fixture(day_id, PeriodStatus::Open, false);
    let (following_daily, following_daily_state) =
        daily_fixture(day_id + 1, PeriodStatus::Open, false);
    let (credit_vault, credit_vault_state) = credit_vault_fixture(protocol);
    let (player, mut player_state) = player_fixture(owner);
    player_state.record_kredit_purchase(1).unwrap();
    let claim_pool = 101_990_000;
    let claim_entries = (0..5)
        .map(|index| ArenaBoardEntry {
            player: if index == 0 {
                owner
            } else {
                Pubkey::new_unique()
            },
            score: 100 - index,
            ..ArenaBoardEntry::default()
        })
        .collect::<Vec<_>>();
    let (claim_daily, mut claim_daily_state) =
        daily_fixture(day_id - 1, PeriodStatus::Finalized, true);
    claim_daily_state.score_qualified_players = 5;
    let (claim_board, claim_board_state, claim_board_account, claim_plan) = board_fixture(
        claim_daily,
        day_id - 1,
        DailyBoardKind::Score,
        5,
        claim_pool,
        &claim_entries,
        &[],
    );
    claim_daily_state.ledger = PoolLedger {
        seeded_lamports: claim_pool,
        payout_lamports: claim_plan.paid_lamports,
        rollover_out_lamports: claim_plan.rollover_lamports,
        ..PoolLedger::default()
    };
    let expected_auto_claim = claim_board_state.payout_for_position(0).unwrap();

    let (duplicate_daily, mut duplicate_daily_state) =
        daily_fixture(day_id - 2, PeriodStatus::Finalized, true);
    duplicate_daily_state.score_qualified_players = 5;
    let (duplicate_board, _, duplicate_board_account, duplicate_plan) = board_fixture(
        duplicate_daily,
        day_id - 2,
        DailyBoardKind::Score,
        5,
        claim_pool,
        &claim_entries,
        &[0],
    );
    duplicate_daily_state.ledger = PoolLedger {
        seeded_lamports: claim_pool,
        payout_lamports: duplicate_plan.paid_lamports,
        rollover_out_lamports: duplicate_plan.rollover_lamports,
        ..PoolLedger::default()
    };
    let session_token = session_token_address(owner, actor);
    let session_state = SessionTokenV2 {
        authority: owner,
        target_program: zkube::ID,
        session_signer: actor,
        fee_payer: owner,
        valid_until: day_window(current_daily_state.day_id).unwrap().1,
    };
    let (arena_player, _) = Pubkey::find_program_address(
        &[ARENA_PLAYER_SEED, current_daily.as_ref(), owner.as_ref()],
        &zkube::ID,
    );
    let run_id = player_state.next_run_id;
    let (active_run, _) = Pubkey::find_program_address(
        &[
            ACTIVE_RUN_SEED,
            b"active",
            owner.as_ref(),
            &run_id.to_le_bytes(),
        ],
        &zkube::ID,
    );
    let (score_board, score_board_account) =
        open_board(current_daily, day_id, DailyBoardKind::Score, &[], 0);
    let (theme_board, theme_board_account) =
        open_board(current_daily, day_id, DailyBoardKind::Theme, &[], 0);
    let cadence_funding = Pubkey::find_program_address(&[CADENCE_FUNDING_SEED], &zkube::ID).0;
    let cadence_before = 500_000_000;
    let instruction = anchor_lang::solana_program::instruction::Instruction {
        program_id: zkube::ID,
        accounts: zkube::accounts::EnterArena {
            protocol,
            player_state: player,
            current_daily,
            arena_player,
            score_board,
            theme_board,
            cadence_funding,
            credit_vault,
            active_run,
            payer: actor,
            owner_authority: owner,
            session_token: Some(session_token),
            actor,
            system_program: anchor_lang::system_program::ID,
        }
        .to_account_metas(None),
        data: zkube::instruction::EnterArena { run_id }.data(),
    };
    let claim = |day: u32, daily, board| anchor_lang::solana_program::instruction::Instruction {
        program_id: zkube::ID,
        accounts: zkube::accounts::ClaimDailyPrize {
            protocol,
            arena_daily: daily,
            arena_board: board,
            player_state: player,
            owner_authority: owner,
            session_token: Some(session_token),
            actor,
        }
        .to_account_metas(None),
        data: zkube::instruction::ClaimDailyPrize {
            day_id: day,
            board: DailyBoardKind::Score,
            position: 0,
        }
        .data(),
    };
    let instructions = [
        claim(day_id - 2, duplicate_daily, duplicate_board),
        claim(day_id - 1, claim_daily, claim_board),
        instruction.clone(),
    ];
    let actor_before = 100_000_000;
    let accounts = vec![
        (
            protocol,
            program_account(&protocol_state, 8 + ProtocolConfig::INIT_SPACE),
        ),
        (
            player,
            program_account(&player_state, 8 + PlayerState::INIT_SPACE),
        ),
        (
            current_daily,
            program_account(&current_daily_state, 8 + ArenaDaily::INIT_SPACE),
        ),
        (arena_player, system_account(0)),
        (
            credit_vault,
            serialized_account(
                &credit_vault_state,
                8 + CreditVault::INIT_SPACE,
                zkube::ID,
                ACCOUNT_LAMPORTS + zkube_core::ENTRY_DAILY_LAMPORTS,
            ),
        ),
        (active_run, system_account(0)),
        (score_board, score_board_account),
        (theme_board, theme_board_account),
        (cadence_funding, system_account(cadence_before)),
        (owner, system_account(0)),
        (
            session_token,
            serialized_account(
                &session_state,
                SessionTokenV2::LEN,
                session_keys::ID,
                ACCOUNT_LAMPORTS,
            ),
        ),
        (actor, system_account(actor_before)),
        (anchor_lang::system_program::ID, system_program_account()),
        (
            zkube::ID,
            executable_program_account(Pubkey::from_str_const(
                "BPFLoaderUpgradeab1e11111111111111111111111",
            )),
        ),
        (
            duplicate_daily,
            serialized_account(
                &duplicate_daily_state,
                8 + ArenaDaily::INIT_SPACE,
                zkube::ID,
                ACCOUNT_LAMPORTS + duplicate_plan.paid_lamports - expected_auto_claim,
            ),
        ),
        (duplicate_board, duplicate_board_account),
        (
            claim_daily,
            serialized_account(
                &claim_daily_state,
                8 + ArenaDaily::INIT_SPACE,
                zkube::ID,
                ACCOUNT_LAMPORTS + claim_plan.paid_lamports,
            ),
        ),
        (claim_board, claim_board_account),
    ];
    let suspended_accounts = accounts
        .iter()
        .map(|(address, account)| {
            if *address == current_daily {
                (*address, system_account(0))
            } else {
                (*address, account.clone())
            }
        })
        .collect::<Vec<_>>();
    let mut suspended_runtime = mollusk();
    suspended_runtime.sysvars.clock.unix_timestamp =
        day_window(current_daily_state.day_id).unwrap().0 + 1;
    let refused = suspended_runtime.process_instruction(&instruction, &suspended_accounts);
    assert!(
        refused.program_result.is_err(),
        "a missing suspended Daily must reject entry"
    );

    let mut runtime = mollusk();
    runtime.sysvars.clock.unix_timestamp = day_window(current_daily_state.day_id).unwrap().1 - 1;

    let with_suspension = |until_day: u32| {
        let mut suspended = accounts.clone();
        let mut state = protocol_state.clone();
        state.suspended_until_day = until_day;
        suspended[0].1 = program_account(&state, 8 + ProtocolConfig::INIT_SPACE);
        suspended
    };
    let suspended = with_suspension(day_id + 3);
    let refused = runtime.process_instruction(&instruction, &suspended);
    assert_eq!(
        refused.program_result,
        mollusk_svm::result::ProgramResult::Failure(
            anchor_lang::error::Error::from(zkube::error::ErrorCode::DailyNotScheduled).into()
        )
    );
    for (key, original) in &suspended {
        assert_eq!(resulting_account(&refused, key), original);
    }
    let resumed = runtime.process_instruction(&instruction, &with_suspension(day_id));
    assert!(
        resumed.program_result.is_ok(),
        "{:?}",
        resumed.program_result
    );

    let result = runtime.process_instruction_chain(&instructions, &accounts);
    assert!(result.program_result.is_ok(), "{:?}", result.program_result);

    let credit_vault_after: CreditVault = decode(resulting_account(&result, &credit_vault));
    let current_after: ArenaDaily = decode(resulting_account(&result, &current_daily));
    let player_after: ArenaPlayer = decode(resulting_account(&result, &arena_player));
    let profile_after_entry: PlayerState = decode(resulting_account(&result, &player));
    assert_eq!(
        current_after.ledger.next_pot_lamports,
        zkube_core::ENTRY_DAILY_LAMPORTS
    );
    assert_eq!(
        current_after.ledger.available_lamports().unwrap(),
        current_daily_state.ledger.available_lamports().unwrap()
    );
    assert_eq!(credit_vault_after.available_prize_lamports, 0);
    assert_eq!(current_after.entries_paid, 1);
    assert_eq!(player_after.paid_entries, 1);
    assert_eq!(player_after.active_paid_run_id, run_id);
    assert_eq!(profile_after_entry.kredit_balance, 0);
    let entered: ActiveRun = decode(resulting_account(&result, &active_run));
    let (realm_id, objective) = zkube_core::daily_pair(current_after.day_id);
    let realm = zkube_core::REALM_RULES[usize::from(realm_id - 1)];
    assert_eq!(entered.map_id, realm_id);
    assert_eq!(entered.rules.guardian.to_core().unwrap(), realm.guardian);
    assert_eq!(entered.rules.starting_rows, realm.starting_height);
    assert_eq!(entered.daily_theme.to_core().unwrap(), objective);
    assert_eq!(entered.rules_hash, current_after.rules_hash);
    assert_eq!(
        entered.deadline_at,
        zkube_core::daily_window(current_after.day_id).1
    );
    assert_eq!(
        resulting_account(&result, &owner).lamports,
        expected_auto_claim,
        "auto-claim pays the owner without making it an entry lamport source"
    );
    assert_eq!(
        resulting_account(&result, &current_daily).lamports,
        ACCOUNT_LAMPORTS + zkube_core::ENTRY_DAILY_LAMPORTS
    );
    assert_eq!(
        resulting_account(&result, &credit_vault).lamports,
        ACCOUNT_LAMPORTS
    );
    assert_eq!(
        resulting_account(&result, &claim_daily).lamports,
        ACCOUNT_LAMPORTS + claim_plan.paid_lamports - expected_auto_claim
    );
    let auto_claimed_board: ArenaBoard = decode(resulting_account(&result, &claim_board));
    assert_eq!(auto_claimed_board.claimed_count, 1);
    assert_eq!(auto_claimed_board.claimed_lamports, expected_auto_claim);
    let arena_player_rent = resulting_account(&result, &arena_player).lamports;
    let active_run_rent = resulting_account(&result, &active_run).lamports;
    let actor_after_entry = resulting_account(&result, &actor).lamports;
    assert_eq!(
        actor_after_entry + arena_player_rent + active_run_rent,
        actor_before,
        "the device signer pays only the two player-account rents"
    );
    let funded_row = anchor_lang::prelude::Rent::default()
        .minimum_balance(ArenaBoard::funded_space(1))
        - anchor_lang::prelude::Rent::default().minimum_balance(ArenaBoard::funded_space(0));
    assert_eq!(funded_row, (ARENA_BOARD_FUNDED_ROW_BYTES as u64) * 6_960);
    for board in [score_board, theme_board] {
        assert_eq!(
            resulting_account(&result, &board).lamports,
            anchor_lang::prelude::Rent::default().minimum_balance(ArenaBoard::funded_space(1))
        );
        assert_eq!(
            resulting_account(&result, &board).data.len(),
            ArenaBoard::HEADER_SIZE
        );
    }
    assert_eq!(
        resulting_account(&result, &cadence_funding).lamports,
        cadence_before - 2 * funded_row
    );
    let mut unfunded = accounts.clone();
    unfunded
        .iter_mut()
        .find(|(key, _)| *key == cadence_funding)
        .unwrap()
        .1
        .lamports = 2 * funded_row - 1;
    let refused = runtime.process_instruction(&instruction, &unfunded);
    assert!(refused.program_result.is_err());
    for (key, original) in &unfunded {
        assert_eq!(resulting_account(&refused, key), original);
    }
    let quoted = FirstEntryAccounts::sizes();
    let rent = anchor_lang::prelude::Rent::default();
    for (account, lamports, size) in [
        (arena_player, arena_player_rent, quoted.arena_player),
        (active_run, active_run_rent, quoted.active_run),
    ] {
        assert_eq!(resulting_account(&result, &account).data.len(), size);
        assert_eq!(lamports, rent.minimum_balance(size));
    }

    let mut partial: ActiveRun = decode(resulting_account(&result, &active_run));
    partial.lifecycle = RunLifecycle::Finished;
    partial.finished_at = day_window(current_daily_state.day_id).unwrap().1;
    partial.pending_vrf_counter = 0;
    partial.action_counter = 1;
    partial.daily_score = 1;
    let partial_account = serialized_account(
        &partial,
        8 + ActiveRun::INIT_SPACE,
        zkube::ID,
        active_run_rent,
    );

    let mut terminal: ActiveRun = decode(resulting_account(&result, &active_run));
    terminal.lifecycle = RunLifecycle::Finished;
    terminal.finished_at = day_window(current_daily_state.day_id).unwrap().0 + 1;
    terminal.pending_vrf_counter = 0;
    terminal.action_counter = 0;
    let terminal_account = serialized_account(
        &terminal,
        8 + ActiveRun::INIT_SPACE,
        zkube::ID,
        active_run_rent,
    );
    let consume = anchor_lang::solana_program::instruction::Instruction {
        program_id: zkube::ID,
        accounts: zkube::accounts::ConsumeArenaRun {
            player_state: player,
            arena_daily: Some(current_daily),
            arena_player: Some(arena_player),
            active_run,
            rent_recipient: actor,
            score_board: Some(score_board),
            theme_board: Some(theme_board),
        }
        .to_account_metas(None),
        data: zkube::instruction::ConsumeArenaRun {}.data(),
    };
    let consume_accounts = vec![
        (player, resulting_account(&result, &player).clone()),
        (
            current_daily,
            resulting_account(&result, &current_daily).clone(),
        ),
        (
            arena_player,
            resulting_account(&result, &arena_player).clone(),
        ),
        (active_run, terminal_account),
        (actor, resulting_account(&result, &actor).clone()),
        (
            score_board,
            resulting_account(&result, &score_board).clone(),
        ),
        (
            theme_board,
            resulting_account(&result, &theme_board).clone(),
        ),
    ];
    let scored = mollusk().process_instruction(
        &consume,
        &[
            consume_accounts[0].clone(),
            consume_accounts[1].clone(),
            consume_accounts[2].clone(),
            (active_run, partial_account),
            consume_accounts[4].clone(),
            consume_accounts[5].clone(),
            consume_accounts[6].clone(),
        ],
    );
    assert!(scored.program_result.is_ok(), "{:?}", scored.program_result);
    let score_after = resulting_account(&scored, &score_board);
    assert_eq!(score_after.data.len(), ArenaBoard::open_space(1).unwrap());
    let row = board_rows(score_after, 1)[0];
    assert_eq!((row.player, row.score), (owner, 1));
    assert_eq!(
        resulting_account(&scored, &theme_board).data.len(),
        ArenaBoard::HEADER_SIZE
    );
    let scored_daily: ArenaDaily = decode(resulting_account(&scored, &current_daily));
    assert_eq!(scored_daily.entries_scored, 1);
    assert_eq!(scored_daily.entries_expired, 0);
    assert_eq!(
        scored_daily.entries_scored + scored_daily.entries_expired,
        1
    );

    let consumed = mollusk().process_instruction(&consume, &consume_accounts);
    assert!(
        consumed.program_result.is_ok(),
        "{:?}",
        consumed.program_result
    );
    assert_eq!(
        resulting_account(&consumed, &actor).lamports,
        actor_after_entry + active_run_rent
    );
    assert_eq!(
        resulting_account(&consumed, &actor).lamports + arena_player_rent,
        actor_before
    );
    let consumed_daily: ArenaDaily = decode(resulting_account(&consumed, &current_daily));
    let consumed_player: PlayerState = decode(resulting_account(&consumed, &player));
    assert_eq!(consumed_daily.entries_expired, 1);
    assert_eq!(
        consumed_daily.entries_scored + consumed_daily.entries_expired,
        1
    );
    assert_eq!(consumed_player.active_run_id, 0);

    let caller = Pubkey::new_unique();
    let finalize = anchor_lang::solana_program::instruction::Instruction {
        program_id: zkube::ID,
        accounts: zkube::accounts::FinalizeArenaDaily {
            protocol,
            arena_daily: current_daily,
            following_daily,
            score_board,
            theme_board,
            cadence_funding,
            caller,
        }
        .to_account_metas(None),
        data: zkube::instruction::FinalizeArenaDaily {
            day_id,
            following_day: day_id + 1,
        }
        .data(),
    };
    let mut late = mollusk();
    late.sysvars.clock.unix_timestamp = day_window(current_daily_state.day_id).unwrap().1;
    let waiting = late.process_instruction(
        &finalize,
        &[
            (
                current_daily,
                resulting_account(&consumed, &current_daily).clone(),
            ),
            (
                protocol,
                program_account(&protocol_state, 8 + ProtocolConfig::INIT_SPACE),
            ),
            (
                following_daily,
                program_account(&following_daily_state, 8 + ArenaDaily::INIT_SPACE),
            ),
            (
                score_board,
                resulting_account(&consumed, &score_board).clone(),
            ),
            (
                theme_board,
                resulting_account(&consumed, &theme_board).clone(),
            ),
            (cadence_funding, system_account(500_000_000)),
            (caller, system_account(ACCOUNT_LAMPORTS)),
            (
                zkube::ID,
                executable_program_account(Pubkey::from_str_const(
                    "BPFLoaderUpgradeab1e11111111111111111111111",
                )),
            ),
        ],
    );
    assert!(
        waiting.program_result.is_ok(),
        "{:?}",
        waiting.program_result
    );
    let unchanged: ArenaDaily = decode(resulting_account(&waiting, &current_daily));
    assert!(!unchanged.finalized());
    assert_eq!(
        resulting_account(&waiting, &current_daily),
        resulting_account(&consumed, &current_daily)
    );
}

#[test]
fn prepare_makes_only_todays_daily_once_and_a_repeat_is_a_checked_no_op() {
    let authority = Pubkey::new_unique();
    let caller = Pubkey::new_unique();
    let (protocol, protocol_state) = protocol_fixture(authority, Pubkey::new_unique(), false);
    let today = protocol_state.launch_day_id + 7;
    let (cadence_funding, _) = Pubkey::find_program_address(&[CADENCE_FUNDING_SEED], &zkube::ID);
    let prepare = |day_id: u32| {
        let (daily, _) =
            Pubkey::find_program_address(&[ARENA_DAILY_SEED, &day_id.to_le_bytes()], &zkube::ID);
        anchor_lang::solana_program::instruction::Instruction {
            program_id: zkube::ID,
            accounts: zkube::accounts::PrepareArenaDaily {
                protocol,
                arena_daily: daily,
                score_board: board_address(daily, DailyBoardKind::Score).0,
                theme_board: board_address(daily, DailyBoardKind::Theme).0,
                cadence_funding,
                caller,
                system_program: anchor_lang::system_program::ID,
            }
            .to_account_metas(None),
            data: zkube::instruction::PrepareArenaDaily { day_id }.data(),
        }
    };
    let instruction = prepare(today);
    let missing = instruction.accounts[1].pubkey;
    let funding_before = 500_000_000;
    let accounts_for = |instruction: &anchor_lang::solana_program::instruction::Instruction,
                        state: &ProtocolConfig| {
        vec![
            (
                protocol,
                program_account(state, 8 + ProtocolConfig::INIT_SPACE),
            ),
            (instruction.accounts[1].pubkey, system_account(0)),
            (instruction.accounts[2].pubkey, system_account(0)),
            (instruction.accounts[3].pubkey, system_account(0)),
            (cadence_funding, system_account(funding_before)),
            (caller, system_account(ACCOUNT_LAMPORTS)),
            (anchor_lang::system_program::ID, system_program_account()),
        ]
    };
    let accounts = accounts_for(&instruction, &protocol_state);
    let mut runtime = mollusk();
    runtime.sysvars.clock.unix_timestamp = day_window(today).unwrap().0 + 5;
    for other in [today - 1, today + 1, today + 30] {
        let wrong = prepare(other);
        assert!(runtime
            .process_instruction(&wrong, &accounts_for(&wrong, &protocol_state))
            .program_result
            .is_err());
    }
    let result = runtime.process_instruction(&instruction, &accounts);
    assert!(result.program_result.is_ok(), "{:?}", result.program_result);
    let after: ArenaDaily = decode(resulting_account(&result, &missing));
    assert_eq!(after.day_id, today);
    assert!(!after.finalized());
    assert!(!after.predecessor_rollover_applied);
    assert_eq!(after.predecessor_day, protocol_state.last_prepared_day);
    let advanced: ProtocolConfig = decode(resulting_account(&result, &protocol));
    assert_eq!(advanced.last_prepared_day, today);
    let realm_map_id = zkube_core::daily_pair_with::<SolanaSha256>(today).0;
    let realm = zkube_core::REALM_RULES[usize::from(realm_map_id - 1)];
    assert_eq!(
        after.rules_hash,
        zkube_core::daily_rules_hash(
            today,
            realm.guardian,
            realm.starting_height,
            zkube_core::daily_pair_with::<SolanaSha256>(today).1
        )
        .0
    );
    assert_eq!(after.rules_hash, daily_rules::prepared(today));
    let header_rent =
        anchor_lang::prelude::Rent::default().minimum_balance(ArenaBoard::HEADER_SIZE);
    for kind in [DailyBoardKind::Score, DailyBoardKind::Theme] {
        let account = resulting_account(&result, &board_address(missing, kind).0);
        assert_eq!(account.owner, zkube::ID);
        assert_eq!(account.data.len(), ArenaBoard::HEADER_SIZE);
        assert_eq!(account.lamports, header_rent);
        let board: ArenaBoard = decode(account);
        assert!(board.bound_to(missing, kind));
        assert_eq!((board.day_id, board.payout_count), (today, 0));
    }
    assert_eq!(
        resulting_account(&result, &cadence_funding).lamports
            + resulting_account(&result, &missing).lamports
            + 2 * header_rent,
        funding_before
    );

    let prepared = result.resulting_accounts.clone();
    for later in [5, 3_600, 86_400 * 3] {
        runtime.sysvars.clock.unix_timestamp = day_window(today).unwrap().0 + later;
        let repeat = runtime.process_instruction(&instruction, &prepared);
        assert!(repeat.program_result.is_ok(), "{:?}", repeat.program_result);
        for (address, account) in &prepared {
            assert_eq!(resulting_account(&repeat, address), account);
        }
    }
    let (other_daily, _) = daily_fixture(today + 1, PeriodStatus::Open, false);
    for (index, wrong) in [
        (2, board_address(other_daily, DailyBoardKind::Score).0),
        (3, board_address(missing, DailyBoardKind::Score).0),
        (4, Pubkey::new_unique()),
    ] {
        let mut forged = instruction.clone();
        forged.accounts[index].pubkey = wrong;
        let mut with_wrong = prepared.clone();
        with_wrong.push((
            wrong,
            resulting_account(&result, &instruction.accounts[index].pubkey).clone(),
        ));
        assert!(runtime
            .process_instruction(&forged, &with_wrong)
            .program_result
            .is_err());
    }

    runtime.sysvars.clock.unix_timestamp = day_window(today).unwrap().0 + 5;
    let mut suspended = protocol_state.clone();
    suspended.suspended_until_day = today + 4;
    let resume = prepare(today + 4);
    assert!(runtime
        .process_instruction(&resume, &accounts_for(&resume, &suspended))
        .program_result
        .is_err());
    let during = runtime.process_instruction(&instruction, &accounts_for(&instruction, &suspended));
    assert!(during.program_result.is_ok(), "{:?}", during.program_result);

    let rent = resulting_account(&result, &missing).lamports;
    for donation in [1, rent + 1] {
        let mut prefunded = accounts.clone();
        prefunded
            .iter_mut()
            .find(|(key, _)| *key == missing)
            .unwrap()
            .1
            .lamports = donation;
        let result = runtime.process_instruction(&instruction, &prefunded);
        assert!(result.program_result.is_ok(), "{:?}", result.program_result);
        assert_eq!(
            resulting_account(&result, &missing).lamports,
            rent.max(donation)
        );
        assert_eq!(
            resulting_account(&result, &cadence_funding).lamports,
            funding_before - rent.saturating_sub(donation) - 2 * header_rent
        );
    }
}

#[test]
fn ladder_points_are_credited_once_per_claim() {
    let owner = Pubkey::new_unique();
    let outsider = Pubkey::new_unique();
    let day_id = 20_650;
    let (daily, mut daily_state) = daily_fixture(day_id, PeriodStatus::Finalized, true);
    let mut players = vec![Pubkey::new_unique(), owner];
    players.extend((0..3).map(|_| Pubkey::new_unique()));
    let entries = players
        .iter()
        .enumerate()
        .map(|(index, player)| ArenaBoardEntry {
            player: *player,
            score: 100 - u32::try_from(index).unwrap(),
            ..ArenaBoardEntry::default()
        })
        .collect::<Vec<_>>();
    daily_state.score_qualified_players = 5;
    daily_state.finalized_at = day_window(daily_state.day_id).unwrap().1;
    let pool = 101_990_000;
    let (score_board, score_board_state, score_board_account, plan) =
        board_fixture(daily, day_id, DailyBoardKind::Score, 5, pool, &entries, &[]);
    daily_state.ledger = PoolLedger {
        seeded_lamports: pool,
        payout_lamports: plan.paid_lamports,
        rollover_out_lamports: plan.rollover_lamports,
        ..PoolLedger::default()
    };
    let (player, player_state) = player_fixture(owner);
    let (protocol, protocol_account) = root_fixture(day_id);
    let instruction = anchor_lang::solana_program::instruction::Instruction {
        program_id: zkube::ID,
        accounts: zkube::accounts::ClaimDailyPrize {
            protocol,
            arena_daily: daily,
            arena_board: score_board,
            player_state: player,
            owner_authority: owner,
            session_token: None,
            actor: owner,
        }
        .to_account_metas(None),
        data: zkube::instruction::ClaimDailyPrize {
            day_id,
            board: DailyBoardKind::Score,
            position: 1,
        }
        .data(),
    };
    let daily_before = 1_000_000_000;
    let owner_before = ACCOUNT_LAMPORTS;
    let accounts = vec![
        (
            daily,
            serialized_account(
                &daily_state,
                8 + ArenaDaily::INIT_SPACE,
                zkube::ID,
                daily_before,
            ),
        ),
        (score_board, score_board_account),
        (
            player,
            program_account(&player_state, 8 + PlayerState::INIT_SPACE),
        ),
        (owner, system_account(owner_before)),
        (protocol, protocol_account.clone()),
    ];
    let mut runtime = mollusk();
    runtime.sysvars.clock.unix_timestamp = finalized_at(day_id) + 1;
    let claimed = runtime.process_instruction(&instruction, &accounts);
    assert!(
        claimed.program_result.is_ok(),
        "{:?}",
        claimed.program_result
    );
    let expected = score_board_state.payout_for_position(1).unwrap();
    assert_eq!(
        resulting_account(&claimed, &daily).lamports,
        daily_before - expected
    );
    assert_eq!(
        resulting_account(&claimed, &owner).lamports,
        owner_before + expected
    );
    let claimed_board: ArenaBoard = decode(resulting_account(&claimed, &score_board));
    let claimed_player: PlayerState = decode(resulting_account(&claimed, &player));
    assert_eq!(claimed_board.claimed_count, 1);
    assert_eq!(claimed_board.claimed_lamports, expected);
    assert_eq!(claimed_player.score_record.best_prize_rank, 2);
    assert_eq!(claimed_player.score_record.wins, 0);
    assert_eq!(claimed_player.score_record.rewards_lamports, expected);
    assert_eq!(claimed_player.theme_record, CompetitionRecord::default());
    let expected_points = zkube_core::ladder_points(5, 2).unwrap();
    assert_eq!(claimed_player.ladder_points, u64::from(expected_points));

    let duplicate = runtime.process_instruction(
        &instruction,
        &[
            (daily, resulting_account(&claimed, &daily).clone()),
            (
                score_board,
                resulting_account(&claimed, &score_board).clone(),
            ),
            (player, resulting_account(&claimed, &player).clone()),
            (owner, resulting_account(&claimed, &owner).clone()),
            (protocol, protocol_account.clone()),
        ],
    );
    assert!(duplicate.program_result.is_ok());
    for address in [daily, score_board, player, owner] {
        assert_eq!(
            resulting_account(&duplicate, &address),
            resulting_account(&claimed, &address)
        );
    }
    assert_eq!(
        resulting_account(&duplicate, &daily).lamports,
        daily_before - expected
    );
    assert_eq!(
        resulting_account(&duplicate, &owner).lamports,
        owner_before + expected
    );
    let duplicate_player: PlayerState = decode(resulting_account(&duplicate, &player));
    assert_eq!(duplicate_player.ladder_points, u64::from(expected_points));
    assert_eq!(duplicate_player.score_record.rewards_lamports, expected);

    let (outsider_state, outsider_player) = player_fixture(outsider);
    let outsider_instruction = anchor_lang::solana_program::instruction::Instruction {
        accounts: zkube::accounts::ClaimDailyPrize {
            protocol,
            arena_daily: daily,
            arena_board: score_board,
            player_state: outsider_state,
            owner_authority: outsider,
            session_token: None,
            actor: outsider,
        }
        .to_account_metas(None),
        ..instruction.clone()
    };
    let outsider_result = runtime.process_instruction(
        &outsider_instruction,
        &[
            (daily, accounts[0].1.clone()),
            (score_board, accounts[1].1.clone()),
            (
                outsider_state,
                program_account(&outsider_player, 8 + PlayerState::INIT_SPACE),
            ),
            (outsider, system_account(owner_before)),
            (protocol, protocol_account.clone()),
        ],
    );
    assert!(outsider_result.program_result.is_err());
    assert_eq!(
        resulting_account(&outsider_result, &daily).lamports,
        daily_before
    );
    assert_eq!(
        resulting_account(&outsider_result, &outsider).lamports,
        owner_before
    );

    let mut boundary_runtime = mollusk();
    boundary_runtime.sysvars.clock.unix_timestamp =
        finalized_at(day_id) + zkube_core::DAILY_REWARD_CLAIM_WINDOW_SECONDS;
    let boundary = boundary_runtime.process_instruction(&instruction, &accounts);
    assert!(
        boundary.program_result.is_ok(),
        "{:?}",
        boundary.program_result
    );

    let mut late_runtime = mollusk();
    late_runtime.sysvars.clock.unix_timestamp = finalized_at(day_id)
        + zkube_core::DAILY_REWARD_CLAIM_WINDOW_SECONDS
        + zkube_core::SECONDS_PER_DAY;
    let late = late_runtime.process_instruction(&instruction, &accounts);
    assert!(late.program_result.is_ok());
    for (address, account) in &accounts {
        assert_eq!(resulting_account(&late, address), account);
    }

    let mut unsealed_accounts = accounts.clone();
    daily_state.finalized_at = 0;
    daily_state
        .try_serialize(&mut &mut unsealed_accounts[0].1.data[..])
        .unwrap();
    let unsealed = late_runtime.process_instruction(&instruction, &unsealed_accounts);
    assert!(unsealed.program_result.is_err());
    for (address, account) in &unsealed_accounts {
        assert_eq!(resulting_account(&unsealed, address), account);
    }
}

#[test]
fn sbf_first_deposit_funds_and_launches_the_first_daily() {
    let authority = Pubkey::new_unique();
    let team = Pubkey::new_unique();
    let (protocol, mut protocol_state) = protocol_fixture(authority, team, true);

    protocol_state.launch_day_id = 0;
    protocol_state.last_daily_id = 0;
    let today = 33;
    let (daily, daily_state) = daily_fixture(today, PeriodStatus::Open, false);
    let instruction = anchor_lang::solana_program::instruction::Instruction {
        program_id: zkube::ID,
        accounts: zkube::accounts::DepositArenaDaily {
            protocol,
            arena_daily: daily,
            authority,
            system_program: anchor_lang::system_program::ID,
        }
        .to_account_metas(None),
        data: zkube::instruction::DepositArenaDaily {
            lamports: 10_000_000,
        }
        .data(),
    };
    let accounts = vec![
        (
            protocol,
            program_account(&protocol_state, 8 + ProtocolConfig::INIT_SPACE),
        ),
        (
            daily,
            program_account(&daily_state, 8 + ArenaDaily::INIT_SPACE),
        ),
        (authority, system_account(1_000_000_000)),
        (anchor_lang::system_program::ID, system_program_account()),
    ];
    let mut runtime = mollusk();
    runtime.sysvars.clock.unix_timestamp = day_window(today).unwrap().0 + 1;
    let result = runtime.process_instruction(&instruction, &accounts);
    assert!(result.program_result.is_ok(), "{:?}", result.program_result);
    let protocol_after: ProtocolConfig = decode(resulting_account(&result, &protocol));
    let daily_after: ArenaDaily = decode(resulting_account(&result, &daily));
    assert!(protocol_after.launch_day_id > 0);
    assert_eq!(protocol_after.launch_day_id, today);
    assert_eq!(daily_after.ledger.seeded_lamports, 10_000_000);
    assert!(daily_after.predecessor_rollover_applied);
}

#[test]
fn a_closed_arena_player_returns_rent_to_its_payer() {
    let day_id = 20_656u32;
    let player = Pubkey::new_unique();
    let caller = Pubkey::new_unique();
    let (daily, _) =
        Pubkey::find_program_address(&[ARENA_DAILY_SEED, &day_id.to_le_bytes()], &zkube::ID);
    let (arena_player, player_bump) = Pubkey::find_program_address(
        &[ARENA_PLAYER_SEED, daily.as_ref(), player.as_ref()],
        &zkube::ID,
    );
    let rent_recipient = Pubkey::new_unique();
    let player_state = ArenaPlayer::initialize(daily, player, rent_recipient, player_bump);
    let participant_lamports = ACCOUNT_LAMPORTS;
    let funding_before = 1_000_000;
    let instruction = anchor_lang::solana_program::instruction::Instruction {
        program_id: zkube::ID,
        accounts: zkube::accounts::CloseArenaPlayer {
            arena_daily: daily,
            arena_player,
            rent_recipient,
            caller,
        }
        .to_account_metas(None),
        data: zkube::instruction::CloseArenaPlayer {}.data(),
    };
    let mut accounts = vec![
        (daily, system_account(0)),
        (
            arena_player,
            serialized_account(
                &player_state,
                8 + ArenaPlayer::INIT_SPACE,
                zkube::ID,
                participant_lamports,
            ),
        ),
        (rent_recipient, system_account(funding_before)),
        (caller, system_account(ACCOUNT_LAMPORTS)),
    ];
    let result = mollusk().process_instruction(&instruction, &accounts);
    assert!(result.program_result.is_ok(), "{:?}", result.program_result);
    assert_eq!(
        resulting_account(&result, &rent_recipient).lamports,
        funding_before + participant_lamports
    );
    for (status, closes) in [
        (PeriodStatus::Open, false),
        (PeriodStatus::Open, false),
        (PeriodStatus::Finalized, true),
    ] {
        let (_, parent) = daily_fixture(day_id, status, true);
        accounts[0].1 = program_account(&parent, 8 + ArenaDaily::INIT_SPACE);
        let outcome = mollusk().process_instruction(&instruction, &accounts);
        assert_eq!(outcome.program_result.is_ok(), closes, "{status:?}");
        if closes {
            assert_eq!(
                resulting_account(&outcome, &rent_recipient).lamports,
                funding_before + participant_lamports
            );
        } else {
            assert_eq!(resulting_account(&outcome, &arena_player), &accounts[1].1);
        }
    }
    let (_, parent) = daily_fixture(day_id, PeriodStatus::Finalized, true);
    accounts[0].1 = serialized_account(
        &parent,
        8 + ArenaDaily::INIT_SPACE,
        Pubkey::new_unique(),
        ACCOUNT_LAMPORTS,
    );
    assert!(mollusk()
        .process_instruction(&instruction, &accounts)
        .program_result
        .is_err());
}

fn owner_entry(
    day_id: u32,
    current: Account,
    boards: [(Pubkey, Account); 2],
) -> (
    anchor_lang::solana_program::instruction::Instruction,
    Vec<(Pubkey, Account)>,
) {
    let owner = Pubkey::new_unique();
    let (protocol, mut protocol_state) =
        protocol_fixture(Pubkey::new_unique(), Pubkey::new_unique(), false);
    protocol_state.launch_day_id = day_id - 1;
    let (current_daily, _) = daily_fixture(day_id, PeriodStatus::Open, true);
    let (credit_vault, vault_state) = credit_vault_fixture(protocol);
    let (player, mut player_state) = player_fixture(owner);
    player_state.record_kredit_purchase(1).unwrap();
    let arena_player = Pubkey::find_program_address(
        &[ARENA_PLAYER_SEED, current_daily.as_ref(), owner.as_ref()],
        &zkube::ID,
    )
    .0;
    let run_id = player_state.next_run_id;
    let active_run = Pubkey::find_program_address(
        &[
            ACTIVE_RUN_SEED,
            b"active",
            owner.as_ref(),
            &run_id.to_le_bytes(),
        ],
        &zkube::ID,
    )
    .0;
    let cadence_funding = Pubkey::find_program_address(&[CADENCE_FUNDING_SEED], &zkube::ID).0;
    let instruction = anchor_lang::solana_program::instruction::Instruction {
        program_id: zkube::ID,
        accounts: zkube::accounts::EnterArena {
            protocol,
            player_state: player,
            current_daily,
            arena_player,
            score_board: boards[0].0,
            theme_board: boards[1].0,
            cadence_funding,
            credit_vault,
            active_run,
            payer: owner,
            owner_authority: owner,
            session_token: None,
            actor: owner,
            system_program: anchor_lang::system_program::ID,
        }
        .to_account_metas(None),
        data: zkube::instruction::EnterArena { run_id }.data(),
    };
    let [score, theme] = boards;
    let accounts = vec![
        (
            protocol,
            program_account(&protocol_state, 8 + ProtocolConfig::INIT_SPACE),
        ),
        (
            player,
            program_account(&player_state, 8 + PlayerState::INIT_SPACE),
        ),
        (current_daily, current),
        (arena_player, system_account(0)),
        score,
        theme,
        (cadence_funding, system_account(CADENCE_BEFORE)),
        (
            credit_vault,
            serialized_account(
                &vault_state,
                8 + CreditVault::INIT_SPACE,
                zkube::ID,
                ACCOUNT_LAMPORTS + zkube_core::ENTRY_DAILY_LAMPORTS,
            ),
        ),
        (active_run, system_account(0)),
        (owner, system_account(100_000_000)),
        (anchor_lang::system_program::ID, system_program_account()),
        (
            zkube::ID,
            executable_program_account(Pubkey::from_str_const(
                "BPFLoaderUpgradeab1e11111111111111111111111",
            )),
        ),
    ];
    (instruction, accounts)
}

#[test]
fn a_closed_daily_player_cannot_come_back_on_a_finalized_or_archived_day() {
    let day_id = 20_660;
    let (daily, open) = daily_fixture(day_id, PeriodStatus::Open, true);
    let (_, finalized) = daily_fixture(day_id, PeriodStatus::Finalized, true);
    let open_boards = || {
        [
            open_board(daily, day_id, DailyBoardKind::Score, &[], 0),
            open_board(daily, day_id, DailyBoardKind::Theme, &[], 0),
        ]
    };
    let sealed_boards = || {
        [DailyBoardKind::Score, DailyBoardKind::Theme].map(|kind| {
            let (address, _, account, _) = board_fixture(daily, day_id, kind, 0, 0, &[], &[]);
            (address, account)
        })
    };
    let mut runtime = mollusk();
    runtime.sysvars.clock.unix_timestamp = day_window(day_id).unwrap().0 + 60;

    let (enter, accounts) = owner_entry(
        day_id,
        program_account(&open, 8 + ArenaDaily::INIT_SPACE),
        open_boards(),
    );
    let entered = runtime.process_instruction(&enter, &accounts);
    assert!(
        entered.program_result.is_ok(),
        "{:?}",
        entered.program_result
    );

    let closed = system_account(0);
    for (current, boards, archived) in [
        (
            program_account(&finalized, 8 + ArenaDaily::INIT_SPACE),
            sealed_boards(),
            false,
        ),
        (
            program_account(&finalized, 8 + ArenaDaily::INIT_SPACE),
            open_boards(),
            false,
        ),
        (
            program_account(&finalized, 8 + ArenaDaily::INIT_SPACE),
            sealed_boards(),
            true,
        ),
        (closed.clone(), sealed_boards(), true),
    ] {
        let (enter, mut accounts) = owner_entry(day_id, current, boards);
        if archived {
            let mut protocol: ProtocolConfig = decode(&accounts[0].1);
            protocol.last_daily_id = day_id;
            accounts[0].1 = program_account(&protocol, 8 + ProtocolConfig::INIT_SPACE);
        }
        let refused = runtime.process_instruction(&enter, &accounts);
        assert!(refused.program_result.is_err());
        for (key, original) in &accounts {
            assert_eq!(resulting_account(&refused, key), original);
        }
    }

    let owner = Pubkey::new_unique();
    let (player, mut profile) = player_fixture(owner);
    let run_id = profile.next_run_id;
    profile
        .reserve_arcade_run(run_id, daily, day_window(day_id).unwrap().1)
        .unwrap();
    let (participant, bump) = Pubkey::find_program_address(
        &[ARENA_PLAYER_SEED, daily.as_ref(), owner.as_ref()],
        &zkube::ID,
    );
    let mut entry = ArenaPlayer::initialize(daily, owner, owner, bump);
    entry.paid_entries = 1;
    entry.active_paid_run_id = run_id;
    let (active, active_bump) = Pubkey::find_program_address(
        &[
            ACTIVE_RUN_SEED,
            b"active",
            owner.as_ref(),
            &run_id.to_le_bytes(),
        ],
        &zkube::ID,
    );
    let run = ActiveRun {
        version: ACCOUNT_VERSION,
        owner,
        rent_payer: owner,
        run_id,
        daily_challenge: daily,
        lifecycle: RunLifecycle::Finished,
        finished_at: day_window(day_id).unwrap().0 + 5,
        deadline_at: day_window(day_id).unwrap().1,
        action_counter: 3,
        daily_score: 50,
        objective_total: 50,
        bump: active_bump,
        ..ActiveRun::default()
    };
    let [score, theme] = sealed_boards();
    let mut late = finalized.clone();
    late.entries_paid = 1;
    let consume = anchor_lang::solana_program::instruction::Instruction {
        program_id: zkube::ID,
        accounts: zkube::accounts::ConsumeArenaRun {
            player_state: player,
            arena_daily: Some(daily),
            arena_player: Some(participant),
            active_run: active,
            rent_recipient: owner,
            score_board: Some(score.0),
            theme_board: Some(theme.0),
        }
        .to_account_metas(None),
        data: zkube::instruction::ConsumeArenaRun {}.data(),
    };
    let accounts = vec![
        (
            player,
            program_account(&profile, 8 + PlayerState::INIT_SPACE),
        ),
        (daily, program_account(&late, 8 + ArenaDaily::INIT_SPACE)),
        (
            participant,
            program_account(&entry, 8 + ArenaPlayer::INIT_SPACE),
        ),
        (active, program_account(&run, 8 + ActiveRun::INIT_SPACE)),
        (owner, system_account(ACCOUNT_LAMPORTS)),
        score,
        theme,
    ];
    let refused = mollusk().process_instruction(&consume, &accounts);
    assert!(refused.program_result.is_err());
    for (key, original) in &accounts {
        assert_eq!(resulting_account(&refused, key), original);
    }
}

#[test]
fn purchase_kredits_pays_the_protocol_destination_directly() {
    for count in [1, 10, 25] {
        let owner = Pubkey::new_unique();
        let team = Pubkey::new_unique();
        let (protocol, protocol_state) = protocol_fixture(Pubkey::new_unique(), team, false);
        let (player, profile) = player_fixture(owner);
        let (credit, bump) = Pubkey::find_program_address(&[CREDIT_VAULT_SEED], &zkube::ID);
        let vault = CreditVault {
            version: ACCOUNT_VERSION,
            protocol,
            available_prize_lamports: 0,

            bump,
        };
        let instruction = anchor_lang::solana_program::instruction::Instruction {
            program_id: zkube::ID,
            accounts: zkube::accounts::PurchaseKredits {
                protocol,
                player_state: player,
                credit_vault: credit,
                team_destination: team,
                owner,
                system_program: anchor_lang::system_program::ID,
            }
            .to_account_metas(None),
            data: zkube::instruction::PurchaseKredits {
                kredit_count: count,
            }
            .data(),
        };
        let accounts = vec![
            (
                protocol,
                program_account(&protocol_state, 8 + ProtocolConfig::INIT_SPACE),
            ),
            (
                player,
                program_account(&profile, 8 + PlayerState::INIT_SPACE),
            ),
            (credit, program_account(&vault, 8 + CreditVault::INIT_SPACE)),
            (team, system_account(1_000_000)),
            (owner, system_account(1_000_000_000)),
            (anchor_lang::system_program::ID, system_program_account()),
        ];
        let result = mollusk().process_instruction(&instruction, &accounts);
        assert!(result.program_result.is_ok(), "{:?}", result.program_result);
        let count = u64::from(count);
        assert_eq!(
            resulting_account(&result, &owner).lamports,
            1_000_000_000 - count * ARENA_ENTRY_LAMPORTS
        );
        assert_eq!(
            resulting_account(&result, &team).lamports,
            1_000_000 + count * zkube_core::ENTRY_OPERATOR_LAMPORTS
        );
        assert_eq!(
            resulting_account(&result, &credit).lamports,
            ACCOUNT_LAMPORTS + count * zkube_core::ENTRY_DAILY_LAMPORTS
        );
        let saved: PlayerState = decode(resulting_account(&result, &player));
        let vault: CreditVault = decode(resulting_account(&result, &credit));
        assert_eq!(saved.kredit_balance, count);
        assert_eq!(
            vault.available_prize_lamports,
            count * zkube_core::ENTRY_DAILY_LAMPORTS
        );

        let mut wrong_destination = instruction.clone();
        let wrong = Pubkey::new_unique();
        wrong_destination
            .accounts
            .iter_mut()
            .find(|meta| meta.pubkey == team)
            .unwrap()
            .pubkey = wrong;
        let mut invalid_accounts = accounts.clone();
        invalid_accounts.push((wrong, system_account(1_000_000)));
        let rejected = mollusk().process_instruction(&wrong_destination, &invalid_accounts);
        assert!(rejected.program_result.is_err());
        for key in [owner, player, credit, team] {
            assert_eq!(
                resulting_account(&rejected, &key),
                &accounts
                    .iter()
                    .find(|(address, _)| *address == key)
                    .unwrap()
                    .1
            );
        }
    }
}

#[test]
fn purchase_with_the_install_signer_appended_is_the_same_purchase() {
    use anchor_lang::solana_program::instruction::AccountMeta;
    for count in [1, 10, 25] {
        let owner = Pubkey::new_unique();
        let team = Pubkey::new_unique();
        let install = Pubkey::new_unique();
        let (protocol, protocol_state) = protocol_fixture(Pubkey::new_unique(), team, false);
        let (player, profile) = player_fixture(owner);
        let (credit, bump) = Pubkey::find_program_address(&[CREDIT_VAULT_SEED], &zkube::ID);
        let vault = CreditVault {
            version: ACCOUNT_VERSION,
            protocol,
            available_prize_lamports: 0,

            bump,
        };
        let plain = anchor_lang::solana_program::instruction::Instruction {
            program_id: zkube::ID,
            accounts: zkube::accounts::PurchaseKredits {
                protocol,
                player_state: player,
                credit_vault: credit,
                team_destination: team,
                owner,
                system_program: anchor_lang::system_program::ID,
            }
            .to_account_metas(None),
            data: zkube::instruction::PurchaseKredits {
                kredit_count: count,
            }
            .data(),
        };
        let mut presigned = plain.clone();
        presigned
            .accounts
            .push(AccountMeta::new_readonly(install, true));
        let accounts = vec![
            (
                protocol,
                program_account(&protocol_state, 8 + ProtocolConfig::INIT_SPACE),
            ),
            (
                player,
                program_account(&profile, 8 + PlayerState::INIT_SPACE),
            ),
            (credit, program_account(&vault, 8 + CreditVault::INIT_SPACE)),
            (team, system_account(1_000_000)),
            (owner, system_account(1_000_000_000)),
            (anchor_lang::system_program::ID, system_program_account()),
            (install, Account::default()),
        ];
        let expected = mollusk().process_instruction(&plain, &accounts);
        let result = mollusk().process_instruction(&presigned, &accounts);
        assert!(result.program_result.is_ok(), "{:?}", result.program_result);
        for key in [protocol, player, credit, team, owner] {
            assert_eq!(
                resulting_account(&result, &key),
                resulting_account(&expected, &key)
            );
        }
        assert_eq!(resulting_account(&result, &install), &Account::default());
        let saved: PlayerState = decode(resulting_account(&result, &player));
        assert_eq!(saved.kredit_balance, u64::from(count));

        let mut unsigned = presigned.clone();
        unsigned
            .accounts
            .iter_mut()
            .find(|meta| meta.pubkey == owner)
            .unwrap()
            .is_signer = false;
        let refused = mollusk().process_instruction(&unsigned, &accounts);
        assert!(refused.program_result.is_err());
        for (key, original) in &accounts {
            assert_eq!(resulting_account(&refused, key), original);
        }
    }
}

#[test]
fn the_pinned_session_revoke_with_the_install_signer_appended_is_the_same_revoke() {
    use anchor_lang::solana_program::instruction::AccountMeta;
    let directory = std::env::var("SBF_OUT_DIR").unwrap_or_else(|_| "tests/fixtures".into());
    assert!(
        std::path::Path::new(&directory)
            .join("session_keys.so")
            .is_file(),
        "build the pinned session program into {directory} first; see this test's comment"
    );
    let runtime = Mollusk::new(&session_keys::ID, "session_keys");
    let owner = Pubkey::new_unique();
    let install = Pubkey::new_unique();
    let token = session_token_address(owner, install);
    let live = SessionTokenV2 {
        authority: owner,
        target_program: zkube::ID,
        session_signer: install,
        fee_payer: owner,
        valid_until: i64::MAX,
    };
    let mut plain = anchor_lang::solana_program::instruction::Instruction {
        program_id: session_keys::ID,
        accounts: session_keys::accounts::RevokeSessionTokenV2 {
            session_token: token,
            fee_payer: owner,
            authority: owner,
            system_program: anchor_lang::system_program::ID,
        }
        .to_account_metas(None),
        data: session_keys::instruction::RevokeSessionV2 {}.data(),
    };
    plain.accounts[2].is_signer = true;
    let mut presigned = plain.clone();
    presigned
        .accounts
        .push(AccountMeta::new_readonly(install, true));
    let accounts = vec![
        (
            token,
            serialized_account(
                &live,
                SessionTokenV2::LEN,
                session_keys::ID,
                ACCOUNT_LAMPORTS,
            ),
        ),
        (owner, system_account(1_000_000_000)),
        (anchor_lang::system_program::ID, system_program_account()),
        (install, Account::default()),
    ];
    let expected = runtime.process_instruction(&plain, &accounts);
    let result = runtime.process_instruction(&presigned, &accounts);
    assert!(result.program_result.is_ok(), "{:?}", result.program_result);
    for key in [token, owner] {
        assert_eq!(
            resulting_account(&result, &key),
            resulting_account(&expected, &key)
        );
    }
    assert_eq!(resulting_account(&result, &token).lamports, 0);
    assert_eq!(
        resulting_account(&result, &owner).lamports,
        1_000_000_000 + ACCOUNT_LAMPORTS
    );
    assert_eq!(resulting_account(&result, &install), &Account::default());

    let mut unsigned = presigned.clone();
    unsigned.accounts[2].is_signer = false;
    let refused = runtime.process_instruction(&unsigned, &accounts);
    assert!(refused.program_result.is_err());
    assert_eq!(resulting_account(&refused, &token), &accounts[0].1);
}

struct FinalizedBoardFixture {
    protocol: Pubkey,
    result: mollusk_svm::result::InstructionResult,
    daily: Pubkey,
    score_board: Pubkey,
    theme_board: Pubkey,
    cadence_funding: Pubkey,
    rows: Vec<ArenaBoardEntry>,
    plan: BoardPayoutPlan,
}

const CADENCE_BEFORE: u64 = 2_000_000_000;

fn ranked_row(best: u32, rank: u32) -> ArenaBoardEntry {
    let mut player = [7u8; 32];
    player[..4].copy_from_slice(&rank.to_be_bytes());
    ArenaBoardEntry {
        player: Pubkey::new_from_array(player),
        score: best - rank,
        objective_total: u64::from(best - rank),
        finalized_at: i64::from(rank) + 1,
        replay_hash: [1; 32],
    }
}

fn root_fixture(day_id: u32) -> (Pubkey, Account) {
    let (protocol, mut state) = protocol_fixture(Pubkey::new_unique(), Pubkey::new_unique(), false);
    state.launch_day_id = day_id;
    state.last_daily_id = day_id - 1;
    state.last_prepared_day = day_id.saturating_add(1);
    (
        protocol,
        program_account(&state, 8 + ProtocolConfig::INIT_SPACE),
    )
}

fn finalize_board_capacity(
    qualified: u32,
    pool: u64,
    status: PeriodStatus,
    rollover: bool,
    deadline_offset: i64,
) -> FinalizedBoardFixture {
    let day_id = 20_651;
    let (daily, mut state) = daily_fixture(day_id, status, rollover);
    let (following, successor) = daily_fixture(day_id + 1, PeriodStatus::Open, false);
    state.ledger.seeded_lamports = pool;
    state.score_qualified_players = qualified;
    state.theme_qualified_players = qualified;
    state.entries_paid = u64::from(qualified);
    state.entries_scored = u64::from(qualified);
    state.unique_players = qualified;
    let plan = board_payout_plan(pool / 2, qualified).unwrap();
    let retained = qualified.min(ARENA_BOARD_CAPACITY as u32);
    let rows = (0..retained)
        .map(|rank| ranked_row(qualified, rank))
        .collect::<Vec<_>>();
    let (score_board, score_account) =
        open_board(daily, day_id, DailyBoardKind::Score, &rows, qualified);
    let (theme_board, theme_account) =
        open_board(daily, day_id, DailyBoardKind::Theme, &rows, qualified);
    let cadence_funding = Pubkey::find_program_address(&[CADENCE_FUNDING_SEED], &zkube::ID).0;
    let caller = Pubkey::new_unique();
    let (protocol, root) = root_fixture(day_id);
    let instruction = anchor_lang::solana_program::instruction::Instruction {
        program_id: zkube::ID,
        accounts: zkube::accounts::FinalizeArenaDaily {
            protocol,
            arena_daily: daily,
            following_daily: following,
            score_board,
            theme_board,
            cadence_funding,
            caller,
        }
        .to_account_metas(None),
        data: zkube::instruction::FinalizeArenaDaily {
            day_id,
            following_day: day_id + 1,
        }
        .data(),
    };
    let accounts = vec![
        (protocol, root),
        (
            daily,
            serialized_account(
                &state,
                8 + ArenaDaily::INIT_SPACE,
                zkube::ID,
                pool + 100_000_000,
            ),
        ),
        (
            following,
            program_account(&successor, 8 + ArenaDaily::INIT_SPACE),
        ),
        (score_board, score_account),
        (theme_board, theme_account),
        (cadence_funding, system_account(CADENCE_BEFORE)),
        (caller, system_account(ACCOUNT_LAMPORTS)),
    ];
    let mut runtime = mollusk();
    runtime.sysvars.clock.unix_timestamp = day_window(day_id).unwrap().1 + deadline_offset;
    let result = runtime.process_instruction(&instruction, &accounts);
    println!(
        "qualified={qualified}, width={}, paying={}, CU={}, result={:?}",
        plan.width_count, plan.count, result.compute_units_consumed, result.program_result
    );
    FinalizedBoardFixture {
        protocol,
        result,
        daily,
        score_board,
        theme_board,
        cadence_funding,
        rows,
        plan,
    }
}

#[test]
fn full_board_finalization_stays_below_one_million_compute_units() {
    for pool in [1_000_000_000_000_000, u64::MAX - 100_000_000] {
        let fixture = finalize_board_capacity(
            ARENA_BOARD_CAPACITY as u32,
            pool,
            PeriodStatus::Open,
            true,
            0,
        );
        assert!(
            fixture.result.program_result.is_ok(),
            "{:?}",
            fixture.result.program_result
        );
        assert_eq!(fixture.plan.count as usize, ARENA_BOARD_CAPACITY);
        assert!(
            fixture.result.compute_units_consumed < 1_000_000,
            "full-board finalization used {} CU for pool {pool}",
            fixture.result.compute_units_consumed
        );
    }
}

#[test]
fn finalization_never_exceeds_its_worst_case() {
    for qualified in [
        0,
        1,
        9,
        400,
        ARENA_BOARD_CAPACITY as u32,
        ARENA_DAILY_PLAYER_CAPACITY,
    ] {
        for pool in [0, 1_000_000_000, 65_000_000_000_000, u64::MAX / 4] {
            let fixture = finalize_board_capacity(qualified, pool, PeriodStatus::Open, true, 0);
            assert!(
                fixture.result.program_result.is_ok(),
                "{:?}",
                fixture.result.program_result
            );
            let rows = 2 * qualified.min(ARENA_BOARD_CAPACITY as u32);
            let bound = zkube_core::finalization_worst_case_units(rows);
            println!(
                "qualified {qualified}, pool {pool}: {} CU of {bound}",
                fixture.result.compute_units_consumed
            );
            assert!(fixture.result.compute_units_consumed <= bound);
        }
    }
    assert!(
        zkube_core::finalization_worst_case_units(2 * ARENA_BOARD_CAPACITY as u32)
            + zkube_core::FINALIZATION_FOLLOWING_RESERVE_UNITS
            + 100_000
            <= TRANSACTION_COMPUTE_UNITS
    );
}

#[test]
fn optional_cadence_never_overruns_an_entry_after_a_concurrent_expiry_rollover() {
    rollover_after_the_stated_limit(false);
}

#[test]
fn finalization_sizes_a_full_daily_field_in_one_transaction() {
    let count = ARENA_DAILY_PLAYER_CAPACITY;
    for pool in [u64::MAX / 2, 60_000_000_000_000, 40_000_000_000] {
        let fixture = finalize_board_capacity(count, pool, PeriodStatus::Open, true, 0);
        assert!(
            fixture.result.program_result.is_ok(),
            "{:?}",
            fixture.result.program_result
        );
        let board: ArenaBoard = decode(resulting_account(&fixture.result, &fixture.score_board));
        assert_eq!(board.width_count, fixture.plan.width_count);
        assert_eq!(board.width_count == count, pool == u64::MAX / 2);
        assert!(
            fixture.result.compute_units_consumed < 700_000,
            "pool {pool} used {} CU",
            fixture.result.compute_units_consumed
        );
    }
}

#[test]
fn a_full_daily_admits_its_last_player_and_refuses_the_next() {
    let mut world = World::new(20_710);
    let mut daily: ArenaDaily = decode(&world.accounts[&world.daily]);
    daily.unique_players = ARENA_DAILY_PLAYER_CAPACITY - 1;
    let lamports = world.accounts[&world.daily].lamports;
    world.accounts.insert(
        world.daily,
        serialized_account(&daily, 8 + ArenaDaily::INIT_SPACE, zkube::ID, lamports),
    );
    let (last, refused) = (Pubkey::new_unique(), Pubkey::new_unique());
    world.player(last);
    world.player(refused);
    let entered = world.enter(last);
    assert!(
        entered.program_result.is_ok(),
        "{:?}",
        entered.program_result
    );
    let full: ArenaDaily = decode(&world.accounts[&world.daily]);
    assert_eq!(full.unique_players, ARENA_DAILY_PLAYER_CAPACITY);
    let before = world.accounts.clone();
    assert!(world.enter(refused).program_result.is_err());
    assert_eq!(world.accounts, before);
    assert!(world.consume(last, 10, 1, 120).program_result.is_ok());
    let again = world.enter(last);
    assert!(again.program_result.is_ok(), "{:?}", again.program_result);
    let after: ArenaDaily = decode(&world.accounts[&world.daily]);
    assert_eq!(
        (after.unique_players, after.entries_paid),
        (ARENA_DAILY_PLAYER_CAPACITY, 2)
    );
}

#[test]
fn finalization_cuts_to_the_paying_rows_and_returns_the_excess_rent() {
    let rent = anchor_lang::prelude::Rent::default();
    let capacity = ARENA_BOARD_CAPACITY as u32;
    for (qualified, pool) in [
        (0, 0),
        (9, 200_000_000),
        (120, 1_000_000_000_000_000),
        (capacity, 1_000_000_000_000_000),
        (capacity + 500, 40_000_000_000),
    ] {
        let fixture = finalize_board_capacity(qualified, pool, PeriodStatus::Open, true, 0);
        let FinalizedBoardFixture {
            result,
            daily,
            cadence_funding,
            rows,
            plan,
            ..
        } = &fixture;
        assert!(result.program_result.is_ok(), "{:?}", result.program_result);
        let paying = plan.count as usize;
        assert!(paying <= rows.len());
        let finalized: ArenaDaily = decode(resulting_account(result, daily));
        assert!(finalized.finalized());
        let root: ProtocolConfig = decode(resulting_account(result, &fixture.protocol));
        assert_eq!(root.last_daily_id, finalized.day_id);
        assert_ne!(root.daily_root, [0; 32]);
        let space = ArenaBoard::account_space(plan.count).unwrap();
        for (address, kind) in [
            (fixture.score_board, DailyBoardKind::Score),
            (fixture.theme_board, DailyBoardKind::Theme),
        ] {
            let account = resulting_account(result, &address);
            assert_eq!(account.data.len(), space);
            assert_eq!(account.lamports, rent.minimum_balance(space));
            assert_eq!(board_rows(account, paying), rows[..paying]);
            assert!(account.data[ArenaBoard::open_space(paying).unwrap()..]
                .iter()
                .all(|byte| *byte == 0));
            let board: ArenaBoard = decode(account);
            board.validate(*daily, kind, account.data.len()).unwrap();
            assert_eq!(board.qualified_count, qualified);
            assert_eq!(board.payout_count, plan.count);
            assert_eq!(board.capacity_limited, plan.count < plan.width_count);
            assert_eq!((board.claimed_count, board.claimed_lamports), (0, 0));
        }
        assert_eq!(
            resulting_account(result, cadence_funding).lamports,
            CADENCE_BEFORE
                + 2 * (rent.minimum_balance(ArenaBoard::funded_space(qualified))
                    - rent.minimum_balance(space))
        );
        let again = Pubkey::new_unique();
        let mut accounts = result.resulting_accounts.clone();
        accounts.push((again, system_account(ACCOUNT_LAMPORTS)));
        let (stranger, stranger_state) = daily_fixture(20_653, PeriodStatus::Open, false);
        accounts.push((
            stranger,
            program_account(&stranger_state, 8 + ArenaDaily::INIT_SPACE),
        ));
        let finalized_day = 20_651;
        let repeat = |following_day: u32, following_daily| {
            anchor_lang::solana_program::instruction::Instruction {
                program_id: zkube::ID,
                accounts: zkube::accounts::FinalizeArenaDaily {
                    protocol: fixture.protocol,
                    arena_daily: *daily,
                    following_daily,
                    score_board: fixture.score_board,
                    theme_board: fixture.theme_board,
                    cadence_funding: *cadence_funding,
                    caller: again,
                }
                .to_account_metas(None),
                data: zkube::instruction::FinalizeArenaDaily {
                    day_id: finalized_day,
                    following_day,
                }
                .data(),
            }
        };
        let mut later = mollusk();
        later.sysvars.clock.unix_timestamp = day_window(20_651).unwrap().1 + 86_400 * 9;
        let repeated = later.process_instruction(
            &repeat(20_652, daily_fixture(20_652, PeriodStatus::Open, false).0),
            &accounts,
        );
        assert!(
            repeated.program_result.is_ok(),
            "{:?}",
            repeated.program_result
        );
        for (address, account) in &accounts {
            assert_eq!(resulting_account(&repeated, address), account);
        }
        let elsewhere = later.process_instruction(&repeat(20_653, stranger), &accounts);
        assert!(
            elsewhere.program_result.is_ok(),
            "{:?}",
            elsewhere.program_result
        );
        for (address, account) in &accounts {
            assert_eq!(resulting_account(&elsewhere, address), account);
        }
        assert!(later
            .process_instruction(&repeat(20_652, stranger), &accounts)
            .program_result
            .is_err());
    }
}

#[test]
fn a_missed_funding_day_finalizes_after_its_window_and_rollover() {
    for (rollover, deadline_offset, landed, finalized) in [
        (false, 0, true, false),
        (true, -1, false, false),
        (true, 0, true, true),
    ] {
        let fixture = finalize_board_capacity(0, 0, PeriodStatus::Open, rollover, deadline_offset);
        assert_eq!(fixture.result.program_result.is_ok(), landed);
        if landed {
            let daily: ArenaDaily = decode(resulting_account(&fixture.result, &fixture.daily));
            assert_eq!(daily.finalized(), finalized);
        }
    }
}

#[test]
fn an_expired_orphan_closes_without_period_accounts() {
    let owner = Pubkey::new_unique();
    let payer = Pubkey::new_unique();
    let (player, mut profile) = player_fixture(owner);
    let run_id = profile.next_run_id;
    profile
        .reserve_arcade_run(run_id, Pubkey::new_unique(), 100)
        .unwrap();
    profile.expire_arcade_run(run_id).unwrap();
    let (active, bump) = Pubkey::find_program_address(
        &[
            ACTIVE_RUN_SEED,
            b"active",
            owner.as_ref(),
            &run_id.to_le_bytes(),
        ],
        &zkube::ID,
    );
    let run = ActiveRun {
        version: ACCOUNT_VERSION,
        owner,
        rent_payer: payer,
        run_id,
        bump,
        ..ActiveRun::default()
    };
    let instruction = anchor_lang::solana_program::instruction::Instruction {
        program_id: zkube::ID,
        accounts: zkube::accounts::ConsumeArenaRun {
            player_state: player,
            arena_daily: None,
            arena_player: None,
            active_run: active,
            rent_recipient: payer,
            score_board: None,
            theme_board: None,
        }
        .to_account_metas(None),
        data: zkube::instruction::ConsumeArenaRun {}.data(),
    };
    let accounts = vec![
        (
            player,
            program_account(&profile, 8 + PlayerState::INIT_SPACE),
        ),
        (active, program_account(&run, 8 + ActiveRun::INIT_SPACE)),
        (payer, system_account(100)),
        (
            zkube::ID,
            executable_program_account(Pubkey::from_str_const(
                "BPFLoaderUpgradeab1e11111111111111111111111",
            )),
        ),
    ];
    let result = mollusk().process_instruction(&instruction, &accounts);
    assert!(result.program_result.is_ok(), "{:?}", result.program_result);
    assert_eq!(
        resulting_account(&result, &payer).lamports,
        ACCOUNT_LAMPORTS + 100
    );
    assert!(resulting_account(&result, &active).data.is_empty());
    let updated: PlayerState = decode(resulting_account(&result, &player));
    assert_eq!(updated.orphan_run_id, 0);
    let mut expected = Vec::new();
    profile.release_orphan(run_id).unwrap();
    profile.try_serialize(&mut expected).unwrap();
    assert_eq!(
        &resulting_account(&result, &player).data[..expected.len()],
        expected
    );
}

fn upgradeable_program_accounts(upgrade_authority: Option<Pubkey>) -> (Pubkey, Account, Account) {
    use solana_loader_v3_interface::state::UpgradeableLoaderState;
    let loader = Pubkey::from_str_const("BPFLoaderUpgradeab1e11111111111111111111111");
    let program_data = Pubkey::find_program_address(&[zkube::ID.as_ref()], &loader).0;
    let mut program = executable_program_account(loader);
    program.data = bincode::serialize(&UpgradeableLoaderState::Program {
        programdata_address: program_data,
    })
    .unwrap();
    let data = Account {
        lamports: ACCOUNT_LAMPORTS,
        data: bincode::serialize(&UpgradeableLoaderState::ProgramData {
            slot: 1,
            upgrade_authority_address: upgrade_authority,
        })
        .unwrap(),
        owner: loader,
        executable: false,
        rent_epoch: 0,
    };
    (program_data, program, data)
}

#[test]
fn an_untrusted_initializer_cannot_claim_the_protocol() {
    let upgrade_authority = Pubkey::new_unique();
    let governance = Pubkey::new_unique();
    let attacker = Pubkey::new_unique();
    let team = Pubkey::new_unique();
    let protocol = Pubkey::find_program_address(&[PROTOCOL_CONFIG_SEED], &zkube::ID).0;
    let vault = Pubkey::find_program_address(&[CREDIT_VAULT_SEED], &zkube::ID).0;
    let (program_data, program, data) = upgradeable_program_accounts(Some(upgrade_authority));
    let instruction =
        |authority, signer, program_data| anchor_lang::solana_program::instruction::Instruction {
            program_id: zkube::ID,
            accounts: zkube::accounts::InitializeProtocol {
                protocol,
                credit_vault: vault,
                team_destination: team,
                authority,
                upgrade_authority: signer,
                program: zkube::ID,
                program_data,
                system_program: anchor_lang::system_program::ID,
            }
            .to_account_metas(None),
            data: zkube::instruction::InitializeProtocol {
                args: zkube::InitializeProtocolArgs {
                    team_destination: team,
                    replay_domain: [9; 32],
                },
            }
            .data(),
        };
    let accounts = |program_data_key: Pubkey, data: Account| {
        vec![
            (protocol, system_account(0)),
            (vault, system_account(0)),
            (team, system_account(0)),
            (governance, system_account(ACCOUNT_LAMPORTS)),
            (attacker, system_account(ACCOUNT_LAMPORTS)),
            (upgrade_authority, system_account(ACCOUNT_LAMPORTS)),
            (zkube::ID, program.clone()),
            (program_data_key, data),
            (anchor_lang::system_program::ID, system_program_account()),
        ]
    };
    let honest = accounts(program_data, data.clone());
    let reject = |instruction, accounts: &Vec<(Pubkey, Account)>| {
        let rejected = mollusk().process_instruction(&instruction, accounts);
        assert!(rejected.program_result.is_err());
        assert_eq!(resulting_account(&rejected, &protocol), &system_account(0));
        assert_eq!(resulting_account(&rejected, &vault), &system_account(0));
    };

    reject(instruction(attacker, attacker, program_data), &honest);
    let forged = Pubkey::new_unique();
    let (_, _, forged_data) = upgradeable_program_accounts(Some(attacker));
    reject(
        instruction(attacker, attacker, forged),
        &accounts(forged, forged_data.clone()),
    );
    let mut foreign = forged_data;
    foreign.owner = anchor_lang::system_program::ID;
    reject(
        instruction(attacker, attacker, program_data),
        &accounts(program_data, foreign),
    );
    let (_, _, renounced) = upgradeable_program_accounts(None);
    reject(
        instruction(attacker, attacker, program_data),
        &accounts(program_data, renounced),
    );

    let initialized = mollusk().process_instruction(
        &instruction(governance, upgrade_authority, program_data),
        &honest,
    );
    assert!(
        initialized.program_result.is_ok(),
        "{:?}",
        initialized.program_result
    );
    let state: ProtocolConfig = decode(resulting_account(&initialized, &protocol));
    assert_eq!(state.authority, governance);
    assert_eq!(state.team_destination, team);
    assert!(state.paused);

    let mut again = honest.clone();
    again[0].1 = resulting_account(&initialized, &protocol).clone();
    again[1].1 = resulting_account(&initialized, &vault).clone();
    let repeated = mollusk().process_instruction(
        &instruction(governance, upgrade_authority, program_data),
        &again,
    );
    assert!(repeated.program_result.is_err());
}

#[test]
fn finalization_rejects_skipping_its_funding_successor() {
    for day_id in [20_651, u32::MAX - 2] {
        let (daily, mut state) = daily_fixture(day_id, PeriodStatus::Open, true);
        state.ledger.seeded_lamports = 5_000_000;
        let (next, next_state) = daily_fixture(day_id + 1, PeriodStatus::Open, false);
        let (later, later_state) = daily_fixture(day_id + 2, PeriodStatus::Open, false);
        let board = |kind: DailyBoardKind| {
            Pubkey::find_program_address(
                &[ARENA_BOARD_SEED, daily.as_ref(), kind.seed()],
                &zkube::ID,
            )
            .0
        };
        let cadence_funding = Pubkey::find_program_address(&[CADENCE_FUNDING_SEED], &zkube::ID).0;
        let caller = Pubkey::new_unique();
        let (protocol, root) = root_fixture(day_id);
        let finalize = |following_day: u32| anchor_lang::solana_program::instruction::Instruction {
            program_id: zkube::ID,
            accounts: zkube::accounts::FinalizeArenaDaily {
                protocol,
                arena_daily: daily,
                following_daily: daily_fixture(following_day, PeriodStatus::Open, false).0,
                score_board: board(DailyBoardKind::Score),
                theme_board: board(DailyBoardKind::Theme),
                cadence_funding,
                caller,
            }
            .to_account_metas(None),
            data: zkube::instruction::FinalizeArenaDaily {
                day_id,
                following_day,
            }
            .data(),
        };
        let accounts = vec![
            (protocol, root),
            (
                daily,
                serialized_account(
                    &state,
                    8 + ArenaDaily::INIT_SPACE,
                    zkube::ID,
                    ACCOUNT_LAMPORTS + 5_000_000,
                ),
            ),
            (
                next,
                program_account(&next_state, 8 + ArenaDaily::INIT_SPACE),
            ),
            (
                later,
                program_account(&later_state, 8 + ArenaDaily::INIT_SPACE),
            ),
            open_board(daily, day_id, DailyBoardKind::Score, &[], 0),
            open_board(daily, day_id, DailyBoardKind::Theme, &[], 0),
            (cadence_funding, system_account(500_000_000)),
            (caller, system_account(ACCOUNT_LAMPORTS)),
        ];
        let mut runtime = mollusk();
        runtime.sysvars.clock.unix_timestamp = day_window(day_id).unwrap().1;

        let skipped = runtime.process_instruction(&finalize(day_id + 2), &accounts);
        assert!(skipped.program_result.is_err());
        for (key, original) in &accounts {
            assert_eq!(resulting_account(&skipped, key), original);
        }

        let settled = runtime.process_instruction(&finalize(day_id + 1), &accounts);
        assert!(
            settled.program_result.is_ok(),
            "{:?}",
            settled.program_result
        );
        let successor: ArenaDaily = decode(resulting_account(&settled, &next));
        assert!(successor.predecessor_rollover_applied);
        assert_eq!(successor.ledger.rollover_in_lamports, 5_000_000);
        let untouched: ArenaDaily = decode(resulting_account(&settled, &later));
        assert!(!untouched.predecessor_rollover_applied);
    }
}

struct World {
    runtime: Mollusk,
    accounts: std::collections::HashMap<Pubkey, Account>,
    day_id: u32,
    daily: Pubkey,
    following: Pubkey,
    protocol: Pubkey,
    credit_vault: Pubkey,
    cadence_funding: Pubkey,
}

impl World {
    fn new(day_id: u32) -> Self {
        let mut accounts = std::collections::HashMap::new();
        let (protocol, mut protocol_state) =
            protocol_fixture(Pubkey::new_unique(), Pubkey::new_unique(), false);
        protocol_state.launch_day_id = day_id;
        protocol_state.last_daily_id = day_id - 1;
        protocol_state.last_prepared_day = day_id + 1;
        let (daily, state) = daily_fixture(day_id, PeriodStatus::Open, true);
        let (following, following_state) = daily_fixture(day_id + 1, PeriodStatus::Open, false);
        let (credit_vault, mut vault_state) = credit_vault_fixture(protocol);
        vault_state.available_prize_lamports = 1_000 * zkube_core::ENTRY_DAILY_LAMPORTS;
        let cadence_funding = Pubkey::find_program_address(&[CADENCE_FUNDING_SEED], &zkube::ID).0;
        accounts.insert(
            protocol,
            program_account(&protocol_state, 8 + ProtocolConfig::INIT_SPACE),
        );
        accounts.insert(daily, program_account(&state, 8 + ArenaDaily::INIT_SPACE));
        accounts.insert(
            following,
            program_account(&following_state, 8 + ArenaDaily::INIT_SPACE),
        );
        accounts.insert(
            credit_vault,
            serialized_account(
                &vault_state,
                8 + CreditVault::INIT_SPACE,
                zkube::ID,
                ACCOUNT_LAMPORTS + vault_state.available_prize_lamports,
            ),
        );
        for kind in [DailyBoardKind::Score, DailyBoardKind::Theme] {
            let (address, account) = open_board(daily, day_id, kind, &[], 0);
            accounts.insert(address, account);
        }
        accounts.insert(cadence_funding, system_account(CADENCE_BEFORE));
        accounts.insert(anchor_lang::system_program::ID, system_program_account());
        accounts.insert(
            zkube::ID,
            executable_program_account(Pubkey::from_str_const(
                "BPFLoaderUpgradeab1e11111111111111111111111",
            )),
        );
        let mut runtime = mollusk();
        runtime.sysvars.clock.unix_timestamp = day_window(day_id).unwrap().0 + 60;
        Self {
            runtime,
            accounts,
            day_id,
            daily,
            following,
            protocol,
            credit_vault,
            cadence_funding,
        }
    }

    fn run(
        &mut self,
        instruction: &anchor_lang::solana_program::instruction::Instruction,
    ) -> mollusk_svm::result::InstructionResult {
        let mut keys = instruction
            .accounts
            .iter()
            .map(|meta| meta.pubkey)
            .chain([anchor_lang::system_program::ID, zkube::ID])
            .collect::<Vec<_>>();
        keys.sort();
        keys.dedup();
        let accounts = keys
            .into_iter()
            .map(|key| {
                (
                    key,
                    self.accounts
                        .get(&key)
                        .cloned()
                        .unwrap_or_else(|| system_account(0)),
                )
            })
            .collect::<Vec<_>>();
        let result = self.runtime.process_instruction(instruction, &accounts);
        if result.program_result.is_ok() {
            self.accounts
                .extend(result.resulting_accounts.iter().cloned());
        }
        result
    }

    fn board(&self, kind: DailyBoardKind) -> &Account {
        &self.accounts[&board_address(self.daily, kind).0]
    }

    fn player(&mut self, owner: Pubkey) {
        let (address, mut state) = player_fixture(owner);
        state.record_kredit_purchase(100).unwrap();
        self.accounts.insert(
            address,
            program_account(&state, 8 + PlayerState::INIT_SPACE),
        );
        self.accounts.insert(owner, system_account(1_000_000_000));
    }

    fn run_address(&self, owner: Pubkey) -> (Pubkey, u64) {
        let profile: PlayerState = decode(&self.accounts[&player_fixture(owner).0]);
        let run_id = if profile.active_run_id != 0 {
            profile.active_run_id
        } else {
            profile.next_run_id
        };
        (
            Pubkey::find_program_address(
                &[
                    ACTIVE_RUN_SEED,
                    b"active",
                    owner.as_ref(),
                    &run_id.to_le_bytes(),
                ],
                &zkube::ID,
            )
            .0,
            run_id,
        )
    }

    fn arena_player(&self, owner: Pubkey) -> Pubkey {
        Pubkey::find_program_address(
            &[ARENA_PLAYER_SEED, self.daily.as_ref(), owner.as_ref()],
            &zkube::ID,
        )
        .0
    }

    fn enter(&mut self, owner: Pubkey) -> mollusk_svm::result::InstructionResult {
        let (active_run, run_id) = self.run_address(owner);
        let instruction = anchor_lang::solana_program::instruction::Instruction {
            program_id: zkube::ID,
            accounts: zkube::accounts::EnterArena {
                protocol: self.protocol,
                player_state: player_fixture(owner).0,
                current_daily: self.daily,
                arena_player: self.arena_player(owner),
                score_board: board_address(self.daily, DailyBoardKind::Score).0,
                theme_board: board_address(self.daily, DailyBoardKind::Theme).0,
                cadence_funding: self.cadence_funding,
                credit_vault: self.credit_vault,
                active_run,
                payer: owner,
                owner_authority: owner,
                session_token: None,
                actor: owner,
                system_program: anchor_lang::system_program::ID,
            }
            .to_account_metas(None),
            data: zkube::instruction::EnterArena { run_id }.data(),
        };
        self.run(&instruction)
    }

    fn consume(
        &mut self,
        owner: Pubkey,
        score: u32,
        objective_total: u64,
        finished_after: i64,
    ) -> mollusk_svm::result::InstructionResult {
        let (active_run, _) = self.run_address(owner);
        let mut run: ActiveRun = decode(&self.accounts[&active_run]);
        run.lifecycle = RunLifecycle::Finished;
        run.finished_at = day_window(self.day_id).unwrap().0 + finished_after;
        run.pending_vrf_counter = 0;
        run.action_counter = u32::from(score > 0 || objective_total > 0);
        run.daily_score = score;
        run.objective_total = objective_total;
        let lamports = self.accounts[&active_run].lamports;
        self.accounts.insert(
            active_run,
            serialized_account(&run, 8 + ActiveRun::INIT_SPACE, zkube::ID, lamports),
        );
        let instruction = anchor_lang::solana_program::instruction::Instruction {
            program_id: zkube::ID,
            accounts: zkube::accounts::ConsumeArenaRun {
                player_state: player_fixture(owner).0,
                arena_daily: Some(self.daily),
                arena_player: Some(self.arena_player(owner)),
                active_run,
                rent_recipient: run.rent_payer,
                score_board: Some(board_address(self.daily, DailyBoardKind::Score).0),
                theme_board: Some(board_address(self.daily, DailyBoardKind::Theme).0),
            }
            .to_account_metas(None),
            data: zkube::instruction::ConsumeArenaRun {}.data(),
        };
        self.run(&instruction)
    }

    fn finalize(&mut self) -> mollusk_svm::result::InstructionResult {
        let caller = Pubkey::new_unique();
        self.accounts
            .insert(caller, system_account(ACCOUNT_LAMPORTS));
        self.runtime.sysvars.clock.unix_timestamp = day_window(self.day_id).unwrap().1;
        let instruction = anchor_lang::solana_program::instruction::Instruction {
            program_id: zkube::ID,
            accounts: zkube::accounts::FinalizeArenaDaily {
                protocol: self.protocol,
                arena_daily: self.daily,
                following_daily: self.following,
                score_board: board_address(self.daily, DailyBoardKind::Score).0,
                theme_board: board_address(self.daily, DailyBoardKind::Theme).0,
                cadence_funding: self.cadence_funding,
                caller,
            }
            .to_account_metas(None),
            data: zkube::instruction::FinalizeArenaDaily {
                day_id: self.day_id,
                following_day: self.day_id + 1,
            }
            .data(),
        };
        self.run(&instruction)
    }
}

#[test]
fn no_caller_can_choose_board_rows() {
    let scores = [100u32, 90, 80, 70, 60];
    let orders: [[usize; 5]; 6] = [
        [0, 1, 2, 3, 4],
        [4, 3, 2, 1, 0],
        [4, 0, 3, 1, 2],
        [1, 4, 0, 2, 3],
        [2, 3, 4, 0, 1],
        [3, 1, 4, 2, 0],
    ];
    for order in orders {
        let mut world = World::new(20_700);
        let owners = scores.map(|_| Pubkey::new_unique());
        for owner in owners {
            world.player(owner);
            assert!(world.enter(owner).program_result.is_ok());
        }
        let mut daily: ArenaDaily = decode(&world.accounts[&world.daily]);
        daily.ledger.seeded_lamports = 200_000_000;
        let lamports = world.accounts[&world.daily].lamports + 200_000_000;
        world.accounts.insert(
            world.daily,
            serialized_account(&daily, 8 + ArenaDaily::INIT_SPACE, zkube::ID, lamports),
        );
        assert_eq!(board_payout_plan(100_000_000, 5).unwrap().count, 4);
        for index in order {
            let consumed = world.consume(
                owners[index],
                scores[index],
                u64::from(scores[index]),
                10 + index as i64,
            );
            assert!(
                consumed.program_result.is_ok(),
                "{:?}",
                consumed.program_result
            );
        }
        let finalized = world.finalize();
        assert!(
            finalized.program_result.is_ok(),
            "{:?}",
            finalized.program_result
        );
        for kind in [DailyBoardKind::Score, DailyBoardKind::Theme] {
            let account = world.board(kind);
            let board: ArenaBoard = decode(account);
            assert_eq!((board.qualified_count, board.payout_count), (5, 4));
            assert_eq!(
                board_rows(account, 4)
                    .iter()
                    .map(|row| (row.player, row.score))
                    .collect::<Vec<_>>(),
                (0..4)
                    .map(|index| (owners[index], scores[index]))
                    .collect::<Vec<_>>()
            );
        }
    }
}

#[test]
fn board_rows_never_exceed_the_row_rent_their_entrants_paid() {
    let rent = anchor_lang::prelude::Rent::default();
    for (seed, classic) in [(7u64, false), (11, true), (23, false)] {
        let mut world = World::new(20_710);
        let owners = [(); 7].map(|_| Pubkey::new_unique());
        for owner in owners {
            world.player(owner);
        }
        let mut state = seed;
        let mut next = |modulus: u64| {
            state = state
                .wrapping_mul(6_364_136_223_846_793_005)
                .wrapping_add(1_442_695_040_888_963_407);
            (state >> 33) % modulus
        };
        let mut in_flight = std::collections::HashSet::new();
        let mut entrants = std::collections::HashSet::new();
        for step in 0..120 {
            let owner = owners[next(owners.len() as u64) as usize];
            if in_flight.remove(&owner) {
                let (score, objective) = match next(4) {
                    0 => (0, 0),
                    1 => (1 + next(5) as u32, 0),
                    _ => (1 + next(5) as u32, if classic { 0 } else { next(4) }),
                };
                let consumed = world.consume(owner, score, objective, 10 + step);
                assert!(
                    consumed.program_result.is_ok(),
                    "{:?}",
                    consumed.program_result
                );
            } else {
                assert!(world.enter(owner).program_result.is_ok());
                in_flight.insert(owner);
                entrants.insert(owner);
            }
            let daily: ArenaDaily = decode(&world.accounts[&world.daily]);
            assert_eq!(daily.unique_players as usize, entrants.len());
            for (kind, qualified) in [
                (DailyBoardKind::Score, daily.score_qualified_players),
                (DailyBoardKind::Theme, daily.theme_qualified_players),
            ] {
                let account = world.board(kind);
                let rows = ArenaBoard::open_rows(account.data.len()).unwrap();
                assert_eq!(rows as u32, qualified);
                assert!(rows <= entrants.len());
                assert_eq!(
                    account.lamports,
                    rent.minimum_balance(ArenaBoard::funded_space(daily.unique_players))
                );
                assert!(account.lamports >= rent.minimum_balance(account.data.len()));
                let sorted = board_rows(account, rows);
                assert!(sorted
                    .windows(2)
                    .all(|pair| compare_arena_entries(kind, &pair[0], &pair[1]).is_lt()));
            }
            if classic {
                assert_eq!(daily.theme_qualified_players, 0);
            }
        }
        for owner in in_flight {
            assert!(world.consume(owner, 3, 0, 500).program_result.is_ok());
        }
        let finalized = world.finalize();
        assert!(
            finalized.program_result.is_ok(),
            "{:?}",
            finalized.program_result
        );
        let boards =
            [DailyBoardKind::Score, DailyBoardKind::Theme].map(|kind| world.board(kind).clone());
        for account in &boards {
            assert_eq!(account.lamports, rent.minimum_balance(account.data.len()));
        }
        assert_eq!(
            world.accounts[&world.cadence_funding].lamports
                + boards.iter().map(|account| account.lamports).sum::<u64>(),
            CADENCE_BEFORE + 2 * rent.minimum_balance(ArenaBoard::HEADER_SIZE)
        );
    }
}

#[test]
fn consume_keeps_both_boards_sorted_at_capacity() {
    let capacity = ARENA_BOARD_CAPACITY as u32;
    let best = 1_000_000;
    let last = ranked_row(best, capacity - 1);
    let dropped = Pubkey::new_unique();
    let cases: [(u32, Pubkey, Option<ArenaBoardEntry>, u32, Option<usize>); 6] = [
        (capacity - 1, Pubkey::new_unique(), None, best + 1, Some(0)),
        (capacity, Pubkey::new_unique(), None, best + 1, Some(0)),
        (capacity, Pubkey::new_unique(), None, 1, None),
        (capacity, last.player, Some(last), best + 1, Some(0)),
        (
            capacity,
            dropped,
            Some(ArenaBoardEntry {
                player: dropped,
                score: 1,
                objective_total: 1,
                finalized_at: 2,
                replay_hash: [1; 32],
            }),
            best + 1,
            Some(0),
        ),
        (
            capacity,
            Pubkey::new_unique(),
            None,
            last.score + 1,
            Some(capacity as usize - 1),
        ),
    ];
    let mut most = 0;
    for (rows, owner, previous, metric, lands_at) in cases {
        let mut world = World::new(20_651);
        let before = (0..rows)
            .map(|rank| ranked_row(best, rank))
            .collect::<Vec<_>>();
        for kind in [DailyBoardKind::Score, DailyBoardKind::Theme] {
            let (address, account) = open_board(world.daily, world.day_id, kind, &before, capacity);
            world.accounts.insert(address, account);
        }
        let mut daily: ArenaDaily = decode(&world.accounts[&world.daily]);
        daily.unique_players = capacity;
        daily.score_qualified_players = rows;
        daily.theme_qualified_players = rows;
        daily.entries_paid = 1;
        world.accounts.insert(
            world.daily,
            program_account(&daily, 8 + ArenaDaily::INIT_SPACE),
        );
        world.player(owner);
        let (player, mut profile) = player_fixture(owner);
        profile.record_kredit_purchase(1).unwrap();
        let run_id = profile.next_run_id;
        profile
            .reserve_arcade_run(run_id, world.daily, day_window(world.day_id).unwrap().1)
            .unwrap();
        world.accounts.insert(
            player,
            program_account(&profile, 8 + PlayerState::INIT_SPACE),
        );
        let participant = world.arena_player(owner);
        let mut entry = ArenaPlayer::initialize(world.daily, owner, owner, 0);
        entry.bump = Pubkey::find_program_address(
            &[ARENA_PLAYER_SEED, world.daily.as_ref(), owner.as_ref()],
            &zkube::ID,
        )
        .1;
        entry.paid_entries = 2;
        entry.resolved_entries = 1;
        entry.active_paid_run_id = run_id;
        if let Some(previous) = previous {
            entry.score_best = BestRun::of(&previous);
            entry.theme_best = BestRun::of(&previous);
        }
        world.accounts.insert(
            participant,
            program_account(&entry, 8 + ArenaPlayer::INIT_SPACE),
        );
        let (active_run, bump) = Pubkey::find_program_address(
            &[
                ACTIVE_RUN_SEED,
                b"active",
                owner.as_ref(),
                &run_id.to_le_bytes(),
            ],
            &zkube::ID,
        );
        world.accounts.insert(
            active_run,
            program_account(
                &ActiveRun {
                    version: ACCOUNT_VERSION,
                    owner,
                    rent_payer: owner,
                    run_id,
                    daily_challenge: world.daily,
                    deadline_at: day_window(world.day_id).unwrap().1,
                    replay_hash: [5; 32],
                    bump,
                    ..ActiveRun::default()
                },
                8 + ActiveRun::INIT_SPACE,
            ),
        );
        let consumed = world.consume(owner, metric, u64::from(metric), 5_000);
        assert!(
            consumed.program_result.is_ok(),
            "{:?}",
            consumed.program_result
        );
        most = most.max(consumed.compute_units_consumed);
        println!(
            "rows={rows}, lands_at={lands_at:?}, CU={}",
            consumed.compute_units_consumed
        );
        for kind in [DailyBoardKind::Score, DailyBoardKind::Theme] {
            let account = world.board(kind);
            let count = ArenaBoard::open_rows(account.data.len()).unwrap();
            assert_eq!(count, ARENA_BOARD_CAPACITY);
            let after = board_rows(account, count);
            assert!(after
                .windows(2)
                .all(|pair| compare_arena_entries(kind, &pair[0], &pair[1]).is_lt()));
            assert_eq!(after.iter().position(|row| row.player == owner), lands_at);
            if lands_at.is_none() {
                assert_eq!(after, before);
            }
        }
    }
    assert!(most < 60_000, "a consume at capacity used {most} CU");
}

type Ix = anchor_lang::solana_program::instruction::Instruction;
type Outcome = mollusk_svm::result::InstructionResult;

struct Game {
    runtime: Mollusk,
    accounts: std::collections::HashMap<Pubkey, Account>,
    protocol: Pubkey,
    credit_vault: Pubkey,
    cadence_funding: Pubkey,
    authority: Pubkey,
    caller: Pubkey,
}

impl Game {
    fn unlaunched(day: u32) -> Self {
        let authority = Pubkey::new_unique();
        let caller = Pubkey::new_unique();
        let (protocol, mut state) = protocol_fixture(authority, Pubkey::new_unique(), true);
        state.launch_day_id = 0;
        state.last_daily_id = 0;
        state.last_prepared_day = 0;
        let (credit_vault, mut vault) = credit_vault_fixture(protocol);
        vault.available_prize_lamports = 100_000 * zkube_core::ENTRY_DAILY_LAMPORTS;
        let cadence_funding = Pubkey::find_program_address(&[CADENCE_FUNDING_SEED], &zkube::ID).0;
        let mut accounts = std::collections::HashMap::new();
        accounts.insert(
            protocol,
            program_account(&state, 8 + ProtocolConfig::INIT_SPACE),
        );
        accounts.insert(
            credit_vault,
            serialized_account(
                &vault,
                8 + CreditVault::INIT_SPACE,
                zkube::ID,
                ACCOUNT_LAMPORTS + vault.available_prize_lamports,
            ),
        );
        accounts.insert(cadence_funding, system_account(CADENCE_BEFORE));
        accounts.insert(authority, system_account(1_000_000_000_000));
        accounts.insert(caller, system_account(ACCOUNT_LAMPORTS));
        accounts.insert(anchor_lang::system_program::ID, system_program_account());
        accounts.insert(
            zkube::ID,
            executable_program_account(Pubkey::from_str_const(
                "BPFLoaderUpgradeab1e11111111111111111111111",
            )),
        );
        let mut game = Self {
            runtime: mollusk(),
            accounts,
            protocol,
            credit_vault,
            cadence_funding,
            authority,
            caller,
        };
        game.at(day, 1);
        game
    }

    fn launch(&self, day: u32, seed: u64) -> [Ix; 3] {
        [
            self.prepare_as(day, self.authority),
            Ix {
                program_id: zkube::ID,
                accounts: zkube::accounts::DepositArenaDaily {
                    protocol: self.protocol,
                    arena_daily: Self::daily(day),
                    authority: self.authority,
                    system_program: anchor_lang::system_program::ID,
                }
                .to_account_metas(None),
                data: zkube::instruction::DepositArenaDaily { lamports: seed }.data(),
            },
            Ix {
                program_id: zkube::ID,
                accounts: zkube::accounts::SetProtocolPause {
                    protocol: self.protocol,
                    authority: self.authority,
                }
                .to_account_metas(None),
                data: zkube::instruction::SetProtocolPause { paused: false }.data(),
            },
        ]
    }

    fn launched(day: u32, seed: u64) -> Self {
        let mut game = Self::unlaunched(day);
        let launched = game.send(&game.launch(day, seed));
        assert!(
            launched.program_result.is_ok(),
            "{:?}",
            launched.program_result
        );
        game
    }

    fn daily(day: u32) -> Pubkey {
        Pubkey::find_program_address(&[ARENA_DAILY_SEED, &day.to_le_bytes()], &zkube::ID).0
    }

    fn at(&mut self, day: u32, offset: i64) {
        self.runtime.sysvars.clock.unix_timestamp = day_window(day).unwrap().0 + offset;
    }

    fn send(&mut self, instructions: &[Ix]) -> Outcome {
        let mut keys = instructions
            .iter()
            .flat_map(|instruction| instruction.accounts.iter().map(|meta| meta.pubkey))
            .chain([anchor_lang::system_program::ID, zkube::ID])
            .collect::<Vec<_>>();
        keys.sort();
        keys.dedup();
        let accounts = keys
            .into_iter()
            .map(|key| {
                (
                    key,
                    self.accounts
                        .get(&key)
                        .cloned()
                        .unwrap_or_else(|| system_account(0)),
                )
            })
            .collect::<Vec<_>>();
        let result = self
            .runtime
            .process_instruction_chain(instructions, &accounts);
        if result.program_result.is_ok() {
            self.accounts
                .extend(result.resulting_accounts.iter().cloned());
        }
        result
    }

    fn send_metered(&mut self, instructions: &[Ix], budget: u64) -> (bool, u64) {
        let before = self.accounts.clone();
        let limit = self.runtime.compute_budget.compute_unit_limit;
        let (mut left, mut used) = (budget, 0);
        for instruction in instructions {
            self.runtime.compute_budget.compute_unit_limit = left;
            let result = self.send(std::slice::from_ref(instruction));
            used += result.compute_units_consumed;
            if result.program_result.is_err() {
                self.accounts = before;
                self.runtime.compute_budget.compute_unit_limit = limit;
                return (false, used);
            }
            left = left.saturating_sub(result.compute_units_consumed);
        }
        self.runtime.compute_budget.compute_unit_limit = limit;
        (true, used)
    }

    fn total(&self) -> u128 {
        self.accounts
            .values()
            .map(|account| u128::from(account.lamports))
            .sum()
    }

    fn exists(&self, address: &Pubkey) -> bool {
        self.accounts
            .get(address)
            .is_some_and(|account| account.owner == zkube::ID && !account.data.is_empty())
    }

    fn state(&self, day: u32) -> ArenaDaily {
        decode(&self.accounts[&Self::daily(day)])
    }

    fn root(&self) -> ProtocolConfig {
        decode(&self.accounts[&self.protocol])
    }

    fn board(&self, day: u32, kind: DailyBoardKind) -> &Account {
        &self.accounts[&board_address(Self::daily(day), kind).0]
    }

    fn player(&mut self, owner: Pubkey) {
        let (address, mut state) = player_fixture(owner);
        state.record_kredit_purchase(10_000).unwrap();
        self.accounts.insert(
            address,
            program_account(&state, 8 + PlayerState::INIT_SPACE),
        );
        self.accounts.insert(owner, system_account(1_000_000_000));
    }

    fn prepare(&self, day: u32) -> Ix {
        self.prepare_as(day, self.caller)
    }

    fn prepare_as(&self, day: u32, caller: Pubkey) -> Ix {
        let daily = Self::daily(day);
        Ix {
            program_id: zkube::ID,
            accounts: zkube::accounts::PrepareArenaDaily {
                protocol: self.protocol,
                arena_daily: daily,
                score_board: board_address(daily, DailyBoardKind::Score).0,
                theme_board: board_address(daily, DailyBoardKind::Theme).0,
                cadence_funding: self.cadence_funding,
                caller,
                system_program: anchor_lang::system_program::ID,
            }
            .to_account_metas(None),
            data: zkube::instruction::PrepareArenaDaily { day_id: day }.data(),
        }
    }

    fn finalize(&self, day: u32, following: u32) -> Ix {
        let daily = Self::daily(day);
        Ix {
            program_id: zkube::ID,
            accounts: zkube::accounts::FinalizeArenaDaily {
                protocol: self.protocol,
                arena_daily: daily,
                following_daily: Self::daily(following),
                score_board: board_address(daily, DailyBoardKind::Score).0,
                theme_board: board_address(daily, DailyBoardKind::Theme).0,
                cadence_funding: self.cadence_funding,
                caller: self.caller,
            }
            .to_account_metas(None),
            data: zkube::instruction::FinalizeArenaDaily {
                day_id: day,
                following_day: following,
            }
            .data(),
        }
    }

    fn run_of(&self, owner: Pubkey) -> (Pubkey, u64) {
        let profile: PlayerState = decode(&self.accounts[&player_fixture(owner).0]);
        let run_id = if profile.active_run_id != 0 {
            profile.active_run_id
        } else {
            profile.next_run_id
        };
        (Self::run_address(owner, run_id), run_id)
    }

    fn run_address(owner: Pubkey, run_id: u64) -> Pubkey {
        Pubkey::find_program_address(
            &[
                ACTIVE_RUN_SEED,
                b"active",
                owner.as_ref(),
                &run_id.to_le_bytes(),
            ],
            &zkube::ID,
        )
        .0
    }

    fn arena_player(day: u32, owner: Pubkey) -> Pubkey {
        Pubkey::find_program_address(
            &[ARENA_PLAYER_SEED, Self::daily(day).as_ref(), owner.as_ref()],
            &zkube::ID,
        )
        .0
    }

    fn enter(&self, owner: Pubkey, day: u32) -> Ix {
        let profile: PlayerState = decode(&self.accounts[&player_fixture(owner).0]);
        let run_id = profile.next_run_id;
        let daily = Self::daily(day);
        Ix {
            program_id: zkube::ID,
            accounts: zkube::accounts::EnterArena {
                protocol: self.protocol,
                player_state: player_fixture(owner).0,
                current_daily: daily,
                arena_player: Self::arena_player(day, owner),
                score_board: board_address(daily, DailyBoardKind::Score).0,
                theme_board: board_address(daily, DailyBoardKind::Theme).0,
                cadence_funding: self.cadence_funding,
                credit_vault: self.credit_vault,
                active_run: Self::run_address(owner, run_id),
                payer: owner,
                owner_authority: owner,
                session_token: None,
                actor: owner,
                system_program: anchor_lang::system_program::ID,
            }
            .to_account_metas(None),
            data: zkube::instruction::EnterArena { run_id }.data(),
        }
    }

    fn consume(&self, owner: Pubkey, day: u32, run_id: u64) -> Ix {
        let daily = Self::daily(day);
        let present = |address: Pubkey| self.exists(&address).then_some(address);
        Ix {
            program_id: zkube::ID,
            accounts: zkube::accounts::ConsumeArenaRun {
                player_state: player_fixture(owner).0,
                arena_daily: present(daily),
                arena_player: present(Self::arena_player(day, owner)),
                active_run: Self::run_address(owner, run_id),
                rent_recipient: owner,
                score_board: present(board_address(daily, DailyBoardKind::Score).0),
                theme_board: present(board_address(daily, DailyBoardKind::Theme).0),
            }
            .to_account_metas(None),
            data: zkube::instruction::ConsumeArenaRun {}.data(),
        }
    }

    fn settle(&mut self, owner: Pubkey, day: u32, score: u32, objective_total: u64) -> Outcome {
        let (address, run_id) = self.run_of(owner);
        let mut run: ActiveRun = decode(&self.accounts[&address]);
        run.lifecycle = RunLifecycle::Finished;
        run.finished_at = self
            .runtime
            .sysvars
            .clock
            .unix_timestamp
            .min(day_window(day).unwrap().1);
        run.pending_vrf_counter = 0;
        run.action_counter = u32::from(score > 0 || objective_total > 0);
        run.daily_score = score;
        run.objective_total = objective_total;
        let lamports = self.accounts[&address].lamports;
        self.accounts.insert(
            address,
            serialized_account(&run, 8 + ActiveRun::INIT_SPACE, zkube::ID, lamports),
        );
        let consume = self.consume(owner, day, run_id);
        self.send(&[consume])
    }

    fn position(&self, owner: Pubkey, day: u32, kind: DailyBoardKind) -> Option<u32> {
        let account = self.board(day, kind);
        let board: ArenaBoard = decode(account);
        board_rows(account, board.payout_count as usize)
            .iter()
            .position(|row| row.player == owner)
            .map(|position| position as u32)
    }

    fn claim(&self, owner: Pubkey, day: u32, kind: DailyBoardKind, position: u32) -> Ix {
        let daily = Self::daily(day);
        Ix {
            program_id: zkube::ID,
            accounts: zkube::accounts::ClaimDailyPrize {
                protocol: self.protocol,
                arena_daily: daily,
                arena_board: board_address(daily, kind).0,
                player_state: player_fixture(owner).0,
                owner_authority: owner,
                session_token: None,
                actor: owner,
            }
            .to_account_metas(None),
            data: zkube::instruction::ClaimDailyPrize {
                day_id: day,
                board: kind,
                position,
            }
            .data(),
        }
    }

    fn close(&self, day: u32, newest: Option<u32>) -> Ix {
        let daily = Self::daily(day);
        Ix {
            program_id: zkube::ID,
            accounts: zkube::accounts::CloseArenaDaily {
                protocol: self.protocol,
                arena_daily: daily,
                score_board: board_address(daily, DailyBoardKind::Score).0,
                theme_board: board_address(daily, DailyBoardKind::Theme).0,
                newest_daily: newest.map(Self::daily),
                cadence_funding: self.cadence_funding,
                caller: self.caller,
            }
            .to_account_metas(None),
            data: zkube::instruction::CloseArenaDaily {}.data(),
        }
    }

    fn suspend_until(&mut self, day: u32) {
        let suspend = Ix {
            program_id: zkube::ID,
            accounts: zkube::accounts::SetArenaSuspension {
                protocol: self.protocol,
                authority: self.authority,
            }
            .to_account_metas(None),
            data: zkube::instruction::SetArenaSuspension {
                suspended_until_day: day,
            }
            .data(),
        };
        assert!(self.send(&[suspend]).program_result.is_ok());
    }
}

const SEED: u64 = 200_000_000;

#[test]
fn a_day_with_an_abandoned_run_finalizes_on_the_first_claim_after_the_recovery_window() {
    let day = 20_710;
    let mut game = Game::launched(day, SEED);
    let [winner, absent, parked] = [(); 3].map(|()| Pubkey::new_unique());
    for owner in [winner, absent, parked] {
        game.player(owner);
        let entered = game.send(&[game.enter(owner, day)]);
        assert!(
            entered.program_result.is_ok(),
            "{:?}",
            entered.program_result
        );
    }
    game.at(day, 600);
    assert!(game.settle(winner, day, 50, 7).program_result.is_ok());
    let total = game.total();
    let (_, closes_at, recovery_ends_at) = day_window(day).unwrap();
    let (absent_run, absent_run_id) = game.run_of(absent);
    let (parked_run, parked_run_id) = game.run_of(parked);

    let claim_day = day + 1;
    let transaction = |game: &Game| {
        [
            game.prepare(claim_day),
            game.finalize(day, claim_day),
            game.claim(winner, day, DailyBoardKind::Score, 0),
        ]
    };
    for early in [closes_at, recovery_ends_at - 1] {
        game.runtime.sysvars.clock.unix_timestamp = early;
        let before = game.accounts.clone();
        assert!(game.send(&transaction(&game)).program_result.is_err());
        assert_eq!(game.accounts, before);
    }
    game.runtime.sysvars.clock.unix_timestamp = recovery_ends_at;
    let wallet_before = game.accounts[&winner].lamports;
    let claimed = game.send(&transaction(&game));
    assert!(
        claimed.program_result.is_ok(),
        "{:?}",
        claimed.program_result
    );
    println!(
        "prepare + finalize + claim: {} CU",
        claimed.compute_units_consumed
    );

    let finalized = game.state(day);
    assert!(finalized.finalized());
    assert_eq!(
        (
            finalized.entries_paid,
            finalized.entries_scored,
            finalized.entries_expired
        ),
        (3, 1, 2)
    );
    assert_eq!(
        finalized.ledger.payout_lamports + finalized.ledger.rollover_out_lamports,
        SEED
    );
    let next = game.state(claim_day);
    assert_eq!(
        next.ledger.entry_lamports,
        3 * zkube_core::ENTRY_DAILY_LAMPORTS
    );
    assert_eq!(
        next.ledger.rollover_in_lamports,
        finalized.ledger.rollover_out_lamports
    );
    assert!(next.predecessor_rollover_applied);
    let prize = game.accounts[&winner].lamports - wallet_before;
    assert!(prize > 0);
    assert_eq!(game.total(), total);
    assert_eq!(game.root().last_daily_id, day);

    let boards =
        [DailyBoardKind::Score, DailyBoardKind::Theme].map(|kind| game.board(day, kind).clone());
    let rent = game.accounts[&absent_run].lamports;
    let before = game.accounts[&absent].lamports;
    let consume = game.consume(absent, day, absent_run_id);
    let consumed = game.send(&[consume.clone()]);
    assert!(
        consumed.program_result.is_ok(),
        "{:?}",
        consumed.program_result
    );
    assert_eq!(game.accounts[&absent].lamports, before + rent);
    let profile: PlayerState = decode(&game.accounts[&player_fixture(absent).0]);
    assert_eq!((profile.active_run_id, profile.orphan_run_id), (0, 0));
    assert_eq!(game.state(day), finalized);
    for (kind, board) in [DailyBoardKind::Score, DailyBoardKind::Theme]
        .into_iter()
        .zip(&boards)
    {
        assert_eq!(game.board(day, kind), board);
    }
    let after = game.accounts.clone();
    assert!(game.send(&[consume]).program_result.is_err());
    assert_eq!(game.accounts, after);

    game.at(claim_day, 3_600 * 7);
    let entered = game.send(&[game.enter(parked, claim_day)]);
    assert!(
        entered.program_result.is_ok(),
        "{:?}",
        entered.program_result
    );
    let profile: PlayerState = decode(&game.accounts[&player_fixture(parked).0]);
    assert_eq!(profile.orphan_run_id, parked_run_id);
    assert_ne!(profile.active_run_id, 0);
    let before = game.accounts[&parked].lamports;
    let rent = game.accounts[&parked_run].lamports;
    assert!(game
        .send(&[game.consume(parked, day, parked_run_id)])
        .program_result
        .is_ok());
    assert_eq!(game.accounts[&parked].lamports, before + rent);
    assert_eq!(game.state(day), finalized);
    assert_eq!(game.total(), total);
}

#[test]
fn a_quiet_week_resolves_from_the_first_transaction_whoever_sends_it() {
    let day = 20_710;
    let back = day + 9;
    let played = || {
        let mut game = Game::launched(day, SEED);
        let [first, second, newcomer] = [1u8, 2, 3].map(|seed| Pubkey::new_from_array([seed; 32]));
        for owner in [first, second, newcomer] {
            game.player(owner);
        }
        for (owner, score) in [(first, 90), (second, 40)] {
            assert!(game.send(&[game.enter(owner, day)]).program_result.is_ok());
            game.at(day, 900);
            assert!(game
                .settle(owner, day, score, u64::from(score))
                .program_result
                .is_ok());
        }
        (game, first, newcomer)
    };
    let entry = |game: &Game, newcomer| {
        [
            game.prepare(back),
            game.finalize(day, back),
            game.enter(newcomer, back),
        ]
    };
    let claim = |game: &Game, winner| {
        [
            game.prepare(back),
            game.finalize(day, back),
            game.claim(winner, day, DailyBoardKind::Score, 0),
            game.claim(winner, day, DailyBoardKind::Theme, 0),
        ]
    };
    let mut ends = Vec::new();
    for newcomer_first in [true, false] {
        let (mut game, winner, newcomer) = played();
        let total = game.total();
        game.at(back, 120);
        for quiet in day + 1..back {
            assert!(!game.exists(&Game::daily(quiet)));
        }
        let transactions = if newcomer_first {
            [
                entry(&game, newcomer).to_vec(),
                claim(&game, winner).to_vec(),
            ]
        } else {
            [
                claim(&game, winner).to_vec(),
                entry(&game, newcomer).to_vec(),
            ]
        };
        for (index, transaction) in transactions.iter().enumerate() {
            let sent = game.send(transaction);
            assert!(sent.program_result.is_ok(), "{:?}", sent.program_result);
            println!(
                "quiet week, newcomer first {newcomer_first}, transaction {index}: {} CU",
                sent.compute_units_consumed
            );
            let old = game.state(day);
            let new = game.state(back);
            assert!(old.finalized());
            assert_eq!(new.predecessor_day, day);
            assert_eq!(
                new.ledger.entry_lamports,
                2 * zkube_core::ENTRY_DAILY_LAMPORTS
            );
            assert_eq!(
                new.ledger.rollover_in_lamports,
                old.ledger.rollover_out_lamports
            );
            assert_eq!(
                old.ledger.payout_lamports + old.ledger.rollover_out_lamports,
                SEED
            );
            assert_eq!(game.root().last_daily_id, day);
            assert_eq!(game.root().last_prepared_day, back);
            assert_eq!(game.total(), total);
        }
        for quiet in day + 1..back {
            assert!(!game.exists(&Game::daily(quiet)));
        }
        assert_eq!(
            old_claim_deadline(&game, day),
            day_window(back).unwrap().0 + 120 + zkube_core::DAILY_REWARD_CLAIM_WINDOW_SECONDS
        );
        let state = game.state(back);
        assert_eq!(state.entries_paid, 1);
        ends.push((
            game.state(day),
            state,
            game.accounts[&winner].lamports,
            game.board(day, DailyBoardKind::Score).clone(),
        ));
    }
    assert_eq!(ends[0], ends[1]);
}

fn old_claim_deadline(game: &Game, day: u32) -> i64 {
    daily_claim_deadline(&game.state(day)).unwrap()
}

#[test]
fn empty_dailies_are_bounded_finalize_empty_and_close_at_once() {
    let day = 20_710;
    let mut game = Game::launched(day, SEED);
    let total = game.total();
    let rent = anchor_lang::prelude::Rent::default();
    let empty_cost = rent.minimum_balance(8 + ArenaDaily::INIT_SPACE)
        + 2 * rent.minimum_balance(ArenaBoard::HEADER_SIZE);
    println!("one empty Daily holds {empty_cost} lamports of cadence rent");
    let funding_start = game.accounts[&game.cadence_funding].lamports;
    let mut lowest = funding_start;
    for today in day + 1..=day + 30 {
        game.at(today, 60);
        let prepared = game.send(&[game.prepare(today)]);
        assert!(
            prepared.program_result.is_ok(),
            "{:?}",
            prepared.program_result
        );
        let before = game.accounts.clone();
        assert!(game.send(&[game.prepare(today)]).program_result.is_ok());
        assert_eq!(game.accounts, before);
        assert!(game
            .send(&[game.prepare(today + 1)])
            .program_result
            .is_err());
        lowest = lowest.min(game.accounts[&game.cadence_funding].lamports);
        let previous = today - 1;
        let finalized = game.send(&[game.finalize(previous, today)]);
        assert!(
            finalized.program_result.is_ok(),
            "{:?}",
            finalized.program_result
        );
        let old = game.state(previous);
        assert_eq!(
            (old.ledger.payout_lamports, old.ledger.rollover_out_lamports),
            (0, SEED)
        );
        assert_eq!(game.state(today).ledger.rollover_in_lamports, SEED);
        let closed = game.send(&[game.close(previous, None)]);
        assert!(closed.program_result.is_ok(), "{:?}", closed.program_result);
        assert!(!game.exists(&Game::daily(previous)));
        assert_eq!(game.total(), total);
    }
    let worst = funding_start - lowest;
    println!(
        "a month of quiet days each touched once: at most {worst} lamports of cadence funding out at a time"
    );
    assert_eq!(worst, empty_cost);
    assert_eq!(
        game.accounts[&game.cadence_funding].lamports,
        funding_start + empty_cost - empty_cost
    );
    assert_eq!(game.root().last_daily_id, day + 29);
}

#[test]
fn closing_a_daily_moves_what_was_never_claimed_into_the_newest_pot_and_returns_only_rent() {
    let day = 20_710;
    let mut game = Game::launched(day, SEED);
    let players = [(); 5].map(|()| Pubkey::new_unique());
    for (index, owner) in players.into_iter().enumerate() {
        game.player(owner);
        assert!(game.send(&[game.enter(owner, day)]).program_result.is_ok());
        game.at(day, 600 + index as i64);
        assert!(game
            .settle(owner, day, 100 - index as u32, 0)
            .program_result
            .is_ok());
    }
    game.at(day + 1, 60);
    let cadence = [game.prepare(day + 1), game.finalize(day, day + 1)];
    assert!(game.send(&cadence).program_result.is_ok());
    let total = game.total();
    let finalized = game.state(day);
    assert_eq!(finalized.theme_qualified_players, 0);
    let first = game
        .position(players[0], day, DailyBoardKind::Score)
        .unwrap();
    assert!(game
        .send(&[game.claim(players[0], day, DailyBoardKind::Score, first)])
        .program_result
        .is_ok());
    let board: ArenaBoard = decode(game.board(day, DailyBoardKind::Score));
    let unclaimed = finalized.ledger.payout_lamports - board.claimed_lamports;
    assert!(board.claimed_lamports > 0 && unclaimed > 0);
    let deadline = daily_claim_deadline(&finalized).unwrap();

    game.runtime.sysvars.clock.unix_timestamp = deadline;
    let newest = day + 1;
    let before = game.accounts.clone();
    assert!(game
        .send(&[game.close(day, Some(newest))])
        .program_result
        .is_err());
    game.runtime.sysvars.clock.unix_timestamp = deadline + 1;
    let today = day_id_at(deadline + 1).unwrap();
    assert!(game.send(&[game.prepare(today)]).program_result.is_ok());
    let before_close = game.accounts.clone();
    for wrong in [None, Some(newest), Some(day)] {
        assert!(game.send(&[game.close(day, wrong)]).program_result.is_err());
        assert_eq!(game.accounts, before_close);
    }
    let _ = before;
    let cadence_before = game.accounts[&game.cadence_funding].lamports;
    let rents = [
        Game::daily(day),
        board_address(Game::daily(day), DailyBoardKind::Score).0,
        board_address(Game::daily(day), DailyBoardKind::Theme).0,
    ]
    .map(|address| game.accounts[&address].lamports)
    .iter()
    .sum::<u64>()
        - unclaimed;
    let closed = game.send(&[game.close(day, Some(today))]);
    assert!(closed.program_result.is_ok(), "{:?}", closed.program_result);
    println!("close with expiry: {} CU", closed.compute_units_consumed);
    let pot = game.state(today);
    assert_eq!(pot.ledger.rollover_in_lamports, unclaimed);
    assert_eq!(
        game.accounts[&Game::daily(today)].lamports,
        anchor_lang::prelude::Rent::default().minimum_balance(8 + ArenaDaily::INIT_SPACE)
            + unclaimed
    );
    assert_eq!(
        game.accounts[&game.cadence_funding].lamports,
        cadence_before + rents
    );
    assert!(!game.exists(&Game::daily(day)));
    assert_eq!(game.total(), total);
    let second = game.claim(players[1], day, DailyBoardKind::Score, 1);
    let before = game.accounts.clone();
    assert!(game.send(&[second]).program_result.is_ok());
    assert_eq!(game.accounts, before);
    assert!(game
        .send(&[game.close(day, Some(today))])
        .program_result
        .is_err());
}

#[test]
fn a_seeded_launch_day_suspended_before_any_entry_finalizes_empty_and_its_seed_moves_on() {
    let launch = 20_710;
    let resume = launch + 3;
    let mut game = Game::launched(launch, SEED);
    let player = Pubkey::new_unique();
    game.player(player);
    let total = game.total();
    game.suspend_until(resume);
    assert!(game
        .send(&[game.enter(player, launch)])
        .program_result
        .is_err());
    game.at(launch + 1, 60);
    for later in [launch + 2, resume] {
        assert!(game.send(&[game.prepare(later)]).program_result.is_err());
    }
    let carried = game.send(&[game.prepare(launch + 1), game.finalize(launch, launch + 1)]);
    assert!(
        carried.program_result.is_ok(),
        "{:?}",
        carried.program_result
    );
    assert!(game
        .send(&[game.enter(player, launch + 1)])
        .program_result
        .is_err());
    game.at(resume, 60);
    let entered = game.send(&[
        game.prepare(resume),
        game.finalize(launch + 1, resume),
        game.enter(player, resume),
    ]);
    assert!(
        entered.program_result.is_ok(),
        "{:?}",
        entered.program_result
    );
    for empty in [launch, launch + 1] {
        let old = game.state(empty);
        assert_eq!(
            (
                old.entries_paid,
                old.ledger.payout_lamports,
                old.ledger.rollover_out_lamports
            ),
            (0, 0, SEED)
        );
    }
    let pot = game.state(resume);
    assert_eq!(pot.predecessor_day, launch + 1);
    assert_eq!(pot.ledger.available_lamports().unwrap(), SEED);
    assert_eq!(game.root().last_daily_id, launch + 1);
    for empty in [launch, launch + 1] {
        assert!(game.send(&[game.close(empty, None)]).program_result.is_ok());
    }
    assert_eq!(game.total(), total);

    game.at(resume, 900);
    assert!(game.settle(player, resume, 10, 0).program_result.is_ok());
    game.suspend_until(resume + 9);
    game.at(resume + 9, 60);
    let resumed = game.send(&[
        game.prepare(resume + 9),
        game.finalize(resume, resume + 9),
        game.enter(player, resume + 9),
    ]);
    assert!(
        resumed.program_result.is_ok(),
        "{:?}",
        resumed.program_result
    );
    let pot = game.state(resume + 9);
    let played = game.state(resume);
    assert_eq!(
        pot.ledger.rollover_in_lamports,
        played.ledger.rollover_out_lamports
    );
    assert_eq!(pot.ledger.entry_lamports, zkube_core::ENTRY_DAILY_LAMPORTS);
    assert_eq!(game.total(), total);
}

#[test]
fn shortening_a_suspension_takes_effect_at_once_because_no_later_day_is_ever_prepared() {
    for until in [20_810, u32::MAX] {
        let day = 20_710;
        let mut game = Game::launched(day, SEED);
        let player = Pubkey::new_unique();
        game.player(player);
        let total = game.total();
        game.suspend_until(until);
        game.at(day + 1, 60);
        let before = game.accounts.clone();
        assert!(game.send(&[game.prepare(until)]).program_result.is_err());
        assert_eq!(game.accounts, before);
        assert!(game.send(&[game.prepare(day + 1)]).program_result.is_ok());
        assert!(game
            .send(&[game.enter(player, day + 1)])
            .program_result
            .is_err());
        game.suspend_until(0);
        let entered = game.send(&[
            game.prepare(day + 1),
            game.finalize(day, day + 1),
            game.enter(player, day + 1),
        ]);
        assert!(
            entered.program_result.is_ok(),
            "{:?}",
            entered.program_result
        );
        let pot = game.state(day + 1);
        assert_eq!(
            (pot.ledger.rollover_in_lamports, pot.entries_paid),
            (SEED, 1)
        );
        let again = game.accounts.clone();
        assert!(game
            .send(&[game.finalize(day, day + 1)])
            .program_result
            .is_ok());
        assert_eq!(game.accounts, again);
        assert_eq!(game.total(), total);
    }
}

#[test]
fn before_launch_only_the_authority_prepares_and_a_daily_from_before_the_launch_day_closes_at_once()
{
    for gap in [1, 8] {
        let day = 20_710;
        let mut game = Game::unlaunched(day);
        let funding = game.accounts[&game.cadence_funding].lamports;
        let total = game.total();
        let before = game.accounts.clone();
        assert!(game.send(&[game.prepare(day)]).program_result.is_err());
        assert_eq!(game.accounts, before);
        assert!(game
            .send(&[game.prepare_as(day, game.authority)])
            .program_result
            .is_ok());
        let unseeded = game.accounts.clone();
        assert!(game.send(&[game.close(day, None)]).program_result.is_err());
        assert_eq!(
            game.accounts, unseeded,
            "before launch it may still be the launch Daily"
        );
        game.at(day + gap, 60);
        let launched = game.send(&game.launch(day + gap, SEED));
        assert!(
            launched.program_result.is_ok(),
            "{:?}",
            launched.program_result
        );
        assert_eq!(game.root().launch_day_id, day + gap);
        game.at(day + gap + 40, 60);
        let before = game.accounts.clone();
        assert!(game
            .send(&[game.finalize(day, day + gap)])
            .program_result
            .is_ok());
        assert_eq!(game.accounts, before);
        let held = funding - game.accounts[&game.cadence_funding].lamports;
        assert_eq!(held, 2 * 5_226_960);
        assert!(game.send(&[game.close(day, None)]).program_result.is_ok());
        for address in [
            Game::daily(day),
            board_address(Game::daily(day), DailyBoardKind::Score).0,
            board_address(Game::daily(day), DailyBoardKind::Theme).0,
        ] {
            assert!(!game.exists(&address));
        }
        assert_eq!(
            funding - game.accounts[&game.cadence_funding].lamports,
            5_226_960
        );
        let before = game.accounts.clone();
        assert!(game
            .send(&[game.close(day + gap, None)])
            .program_result
            .is_err());
        assert_eq!(game.accounts, before);
        assert_eq!(game.total(), total);
    }
}

#[test]
fn a_backlog_of_empty_dailies_finalizes_from_the_root_forward_whatever_its_length() {
    let day = 20_710;
    let mut game = Game::launched(day, SEED);
    let funding = game.accounts[&game.cadence_funding].lamports;
    let total = game.total();
    for offset in 1..=30 {
        game.at(day + offset, 60);
        assert!(game
            .send(&[game.prepare(day + offset)])
            .program_result
            .is_ok());
        let before = game.accounts.clone();
        assert!(game
            .send(&[game.prepare(day + offset)])
            .program_result
            .is_ok());
        assert_eq!(
            game.accounts, before,
            "one Daily a day, however often it is asked for"
        );
    }
    assert_eq!(
        funding - game.accounts[&game.cadence_funding].lamports,
        30 * 5_226_960
    );
    let mut transactions = 0;
    loop {
        let root = game.root();
        let waiting = (root.last_daily_id + 1..=root.last_prepared_day)
            .filter(|candidate| game.exists(&Game::daily(*candidate)))
            .take(3)
            .collect::<Vec<_>>();
        if waiting.len() < 2 {
            break;
        }
        let steps = waiting
            .windows(2)
            .map(|pair| game.finalize(pair[0], pair[1]))
            .collect::<Vec<_>>();
        let result = game.send(&steps);
        assert!(result.program_result.is_ok(), "{:?}", result.program_result);
        for finalized in &waiting[..waiting.len() - 1] {
            assert!(game
                .send(&[game.close(*finalized, None)])
                .program_result
                .is_ok());
        }
        transactions += 1;
    }
    assert_eq!(transactions, 15);
    assert_eq!(game.root().last_daily_id, day + 29);
    let pot = game.state(day + 30);
    assert_eq!(pot.ledger.available_lamports().unwrap(), SEED);
    assert_eq!(
        funding - game.accounts[&game.cadence_funding].lamports,
        0,
        "only the newest Daily still holds rent, as the launch Daily did"
    );
    assert_eq!(game.total(), total);
}

#[test]
fn lamports_are_conserved_and_a_days_waiting_share_reaches_exactly_one_later_pot() {
    use std::collections::HashMap;
    let rent = anchor_lang::prelude::Rent::default();
    let daily_rent = rent.minimum_balance(8 + ArenaDaily::INIT_SPACE);
    for seed in [1u64, 2, 7, 23, 0xffff_ffff] {
        let launch = 20_710;
        let mut game = Game::launched(launch, SEED);
        let owners = [(); 6].map(|()| Pubkey::new_unique());
        for owner in owners {
            game.player(owner);
        }
        let total = game.total();
        let mut state = seed;
        let mut next = |limit: u64| {
            state = state
                .wrapping_mul(6_364_136_223_846_793_005)
                .wrapping_add(1_442_695_040_888_963_407);
            (state >> 33) % limit
        };
        let mut chain = vec![launch];
        let mut in_flight: HashMap<Pubkey, (u32, u64)> = HashMap::new();
        let mut parked: Vec<(Pubkey, u32, u64)> = Vec::new();
        let mut forwarded: HashMap<u32, u32> = HashMap::new();
        let mut suspended_until = 0;
        if seed % 2 == 0 {
            suspended_until = launch + 2;
            game.suspend_until(suspended_until);
        }

        fn settle_oldest(
            game: &mut Game,
            chain: &[u32],
            forwarded: &mut HashMap<u32, u32>,
            carry: &[Ix],
            daily_rent: u64,
        ) -> bool {
            let Some(index) = chain.iter().position(|day| !forwarded.contains_key(day)) else {
                return false;
            };
            let Some(&successor) = chain.get(index + 1) else {
                return false;
            };
            let day = chain[index];
            let (before, target) = (game.state(day), game.state(successor));
            let mut transaction = vec![game.finalize(day, successor)];
            transaction.extend_from_slice(carry);
            if game.send(&transaction).program_result.is_err() {
                return false;
            }
            let (after, pot) = (game.state(day), game.state(successor));
            assert!(after.finalized());
            let funded = before.ledger.funded_lamports().unwrap();
            assert_eq!(
                after.ledger.payout_lamports + after.ledger.rollover_out_lamports,
                funded
            );
            assert_eq!(
                after.ledger.next_pot_lamports,
                before.ledger.next_pot_lamports
            );
            assert_eq!(
                after.ledger.next_pot_lamports,
                before.entries_paid * zkube_core::ENTRY_DAILY_LAMPORTS
            );
            let pools = [DailyBoardKind::Score, DailyBoardKind::Theme].map(|kind| {
                let board: ArenaBoard = decode(game.board(day, kind));
                board.pool_lamports
            });
            assert_eq!(pools[0] + pools[1], funded);
            assert_eq!(
                pot.ledger.entry_lamports,
                target.ledger.entry_lamports + before.ledger.next_pot_lamports
            );
            assert_eq!(
                pot.ledger.rollover_in_lamports,
                target.ledger.rollover_in_lamports + after.ledger.rollover_out_lamports
            );
            assert_eq!(
                pot.ledger.next_pot_lamports,
                target.ledger.next_pot_lamports
            );
            assert_eq!(
                after.entries_scored + after.entries_expired,
                after.entries_paid
            );
            let claimed = if carry.is_empty() {
                0
            } else {
                [DailyBoardKind::Score, DailyBoardKind::Theme]
                    .map(|kind| {
                        let board: ArenaBoard = decode(game.board(day, kind));
                        board.claimed_lamports
                    })
                    .iter()
                    .sum()
            };
            assert_eq!(
                game.accounts[&Game::daily(day)].lamports,
                daily_rent + after.ledger.payout_lamports - claimed
            );
            assert!(forwarded.insert(day, successor).is_none());
            assert_eq!(game.root().last_daily_id, day);
            true
        }

        for today in launch..launch + 36 {
            if next(7) == 0 {
                suspended_until = today + 1 + next(3) as u32;
                game.suspend_until(suspended_until);
            }
            for step in 0..8 {
                game.at(today, 60 + step * 3_000 + next(600) as i64);
                let owner = owners[next(owners.len() as u64) as usize];
                let newest = *chain.last().unwrap();
                match next(8) {
                    0..=2 => {
                        let mut transaction = Vec::new();
                        if !game.exists(&Game::daily(today)) {
                            transaction.push(game.prepare(today));
                        }
                        transaction.push(game.enter(owner, today));
                        let had = in_flight.get(&owner).copied();
                        let entered = game.send(&transaction);
                        if today < suspended_until {
                            assert!(entered.program_result.is_err());
                        }
                        if entered.program_result.is_ok() {
                            if newest != today {
                                chain.push(today);
                            }
                            if let Some((day, run_id)) = had {
                                parked.push((owner, day, run_id));
                            }
                            let profile: PlayerState =
                                decode(&game.accounts[&player_fixture(owner).0]);
                            in_flight.insert(owner, (today, profile.active_run_id));
                        }
                    }
                    3 | 4 => {
                        if let Some(&(day, _)) = in_flight.get(&owner) {
                            let score = next(4) as u32 * 10;
                            let objective = if next(3) == 0 { 0 } else { next(5) };
                            if game
                                .settle(owner, day, score, objective)
                                .program_result
                                .is_ok()
                            {
                                in_flight.remove(&owner);
                            }
                        }
                    }
                    5 => {
                        if game.send(&[game.prepare(today)]).program_result.is_ok()
                            && newest != today
                        {
                            chain.push(today);
                        }
                    }
                    6 => {
                        let unfinalized = chain
                            .iter()
                            .copied()
                            .find(|day| !forwarded.contains_key(day));
                        let day = chain[next(chain.len() as u64) as usize];
                        if !game.exists(&Game::daily(day)) {
                            continue;
                        }
                        let account = game.board(day, DailyBoardKind::Score);
                        let rows = if game.state(day).finalized() {
                            let board: ArenaBoard = decode(account);
                            board.payout_count as usize
                        } else {
                            ArenaBoard::open_rows(account.data.len()).unwrap()
                        };
                        let Some(position) = board_rows(account, rows)
                            .iter()
                            .position(|row| row.player == owner)
                        else {
                            continue;
                        };
                        let claim = game.claim(owner, day, DailyBoardKind::Score, position as u32);
                        if unfinalized == Some(day) {
                            if !game.exists(&Game::daily(today))
                                && game.send(&[game.prepare(today)]).program_result.is_ok()
                            {
                                chain.push(today);
                            }
                            settle_oldest(&mut game, &chain, &mut forwarded, &[claim], daily_rent);
                        } else {
                            let _ = game.send(&[claim]);
                        }
                    }
                    _ => {
                        settle_oldest(&mut game, &chain, &mut forwarded, &[], daily_rent);
                        let day = chain[next(chain.len() as u64) as usize];
                        if game.exists(&Game::daily(day)) && game.state(day).finalized() {
                            let unfinal_newest =
                                (!game.state(newest).finalized()).then_some(newest);
                            let _ = game.send(&[game.close(day, unfinal_newest)]);
                        }
                        if let Some(index) =
                            (!parked.is_empty()).then(|| next(parked.len() as u64) as usize)
                        {
                            let (who, day, run_id) = parked[index];
                            if game
                                .send(&[game.consume(who, day, run_id)])
                                .program_result
                                .is_ok()
                            {
                                parked.remove(index);
                            }
                        }
                    }
                }
                assert_eq!(game.total(), total, "seed {seed}, day {today}, step {step}");
            }
        }

        let end = launch + 80;
        game.suspend_until(0);
        game.at(end, 60);
        assert!(game.send(&[game.prepare(end)]).program_result.is_ok());
        chain.push(end);
        while settle_oldest(&mut game, &chain, &mut forwarded, &[], daily_rent) {}
        assert_eq!(forwarded.len(), chain.len() - 1);
        for pair in chain.windows(2) {
            assert_eq!(forwarded[&pair[0]], pair[1]);
        }
        for pair in chain.windows(2) {
            if !game.exists(&Game::daily(pair[0])) || !game.exists(&Game::daily(pair[1])) {
                continue;
            }
            let before = game.accounts.clone();
            assert!(game
                .send(&[game.finalize(pair[0], pair[1])])
                .program_result
                .is_ok());
            assert_eq!(game.accounts, before);
        }
        assert_eq!(game.total(), total);
        assert!(chain.len() > 8, "seed {seed} played {} days", chain.len());
    }
}

fn full_day(game: &mut Game, day: u32, pool: u64) {
    let qualified = ARENA_DAILY_PLAYER_CAPACITY;
    let mut state = game.state(day);
    state.ledger.seeded_lamports = pool;
    state.score_qualified_players = qualified;
    state.theme_qualified_players = qualified;
    state.entries_paid = u64::from(qualified);
    state.entries_scored = u64::from(qualified);
    state.unique_players = qualified;
    state.ledger.next_pot_lamports = u64::from(qualified) * zkube_core::ENTRY_DAILY_LAMPORTS;
    let rent = anchor_lang::prelude::Rent::default().minimum_balance(8 + ArenaDaily::INIT_SPACE);
    game.accounts.insert(
        Game::daily(day),
        serialized_account(
            &state,
            8 + ArenaDaily::INIT_SPACE,
            zkube::ID,
            rent + pool + state.ledger.next_pot_lamports,
        ),
    );
    let rows = (0..ARENA_BOARD_CAPACITY as u32)
        .map(|rank| ranked_row(qualified, rank))
        .collect::<Vec<_>>();
    for kind in [DailyBoardKind::Score, DailyBoardKind::Theme] {
        let (address, account) = open_board(Game::daily(day), day, kind, &rows, qualified);
        game.accounts.insert(address, account);
    }
}

const TRANSACTION_COMPUTE_UNITS: u64 = 1_400_000;
const DELEGATION_HEADROOM_UNITS: u64 = 200_000;

#[test]
fn the_largest_cadence_carrying_entry_fits_one_transaction() {
    for pool in [u64::MAX / 4, 100_000_000_000_000, 65_000_000_000_000] {
        let day = 20_710;
        let world = || {
            let mut game = Game::launched(day, SEED);
            full_day(&mut game, day, pool);
            game.at(day + 1, 60);
            assert!(game.send(&[game.prepare(day + 1)]).program_result.is_ok());
            full_day(&mut game, day + 1, 0);
            let player = Pubkey::new_unique();
            game.player(player);
            game.at(day + 2, 60);
            (game, player)
        };
        let units = |game: &mut Game, transaction: &[Ix], stated: u64| {
            let (landed, used) = game.send_metered(transaction, stated);
            assert!(landed && used <= stated);
            used
        };
        let (game, _) = world();
        assert_eq!(client_stated(&game, &[day, day + 1]).0, 1);
        let (mut game, player) = world();
        let (_, stated) = client_stated(&game, &[day]);
        let transaction = [
            game.prepare(day + 2),
            game.finalize(day, day + 1),
            game.enter(player, day + 2),
        ];
        let first = units(&mut game, &transaction, stated);
        assert!(first + DELEGATION_HEADROOM_UNITS <= stated);
        let other = Pubkey::new_unique();
        game.player(other);
        let (_, stated) = client_stated(&game, &[day + 1]);
        let transaction = [
            game.prepare(day + 2),
            game.finalize(day + 1, day + 2),
            game.enter(other, day + 2),
        ];
        let second = units(&mut game, &transaction, stated);
        assert!(second + DELEGATION_HEADROOM_UNITS <= stated);
        assert_eq!(game.root().last_daily_id, day + 1);
        assert_eq!(game.state(day + 2).entries_paid, 2);
        let (mut game, player) = world();
        let stated = zkube_core::FINALIZATION_FOLLOWING_RESERVE_UNITS;
        let transaction = [game.prepare(day + 2), game.enter(player, day + 2)];
        let alone = units(&mut game, &transaction, stated);
        assert!(alone + DELEGATION_HEADROOM_UNITS <= stated);
        assert_eq!(game.state(day + 2).entries_paid, 1);
        let (mut game, _) = world();
        let (_, stated) = client_stated(&game, &[day]);
        let transaction = [game.prepare(day + 2), game.finalize(day, day + 1)];
        let seal = units(&mut game, &transaction, stated);
        println!(
            "pool {pool}: entry with one full finalization {first} and {second} CU, alone {alone}; \
             sealing one {seal}; stated {stated} per finalization"
        );
        let board: ArenaBoard = decode(game.board(day, DailyBoardKind::Score));
        assert_eq!(board.payout_count as usize, ARENA_BOARD_CAPACITY);
    }
}

#[test]
fn an_optional_finalization_someone_else_already_made_never_fails_the_entry() {
    for close_successor in [false, true] {
        let day = 20_710;
        let mut game = Game::launched(day, SEED);
        let owner = Pubkey::new_unique();
        game.player(owner);
        game.at(day + 1, 60);
        assert!(game.send(&[game.prepare(day + 1)]).program_result.is_ok());
        game.at(day + 2, 60);
        assert!(game.send(&[game.prepare(day + 2)]).program_result.is_ok());
        let carried = [game.finalize(day, day + 1), game.enter(owner, day + 2)];
        let total = game.total();
        assert!(game
            .send(&[game.finalize(day, day + 1)])
            .program_result
            .is_ok());
        if close_successor {
            assert!(game
                .send(&[game.finalize(day + 1, day + 2)])
                .program_result
                .is_ok());
            assert!(game
                .send(&[game.close(day + 1, None)])
                .program_result
                .is_ok());
        } else {
            assert!(game.send(&[game.close(day, None)]).program_result.is_ok());
        }
        let root = game.root();
        let entered = game.send(&carried);
        assert!(
            entered.program_result.is_ok(),
            "close_successor={close_successor}: {:?}",
            entered.program_result
        );
        assert_eq!(game.state(day + 2).entries_paid, 1);
        let after = game.root();
        assert_eq!(
            (after.last_daily_id, after.daily_root),
            (root.last_daily_id, root.daily_root)
        );
        assert_eq!(game.total(), total);
    }

    let day = 20_710;
    let mut game = Game::launched(day, SEED);
    game.at(day + 3, 60);
    let before = game.accounts.clone();
    assert!(game
        .send(&[game.finalize(day + 1, day + 2)])
        .program_result
        .is_err());
    let mut misnamed = game.finalize(day, day + 1);
    misnamed.data = zkube::instruction::FinalizeArenaDaily {
        day_id: day + 1,
        following_day: day + 2,
    }
    .data();
    assert!(game.send(&[misnamed]).program_result.is_err());
    for index in [1, 2, 3, 4, 5] {
        let mut forged = game.finalize(day, day + 1);
        forged.accounts[index].pubkey = Pubkey::new_unique();
        assert!(game.send(&[forged]).program_result.is_err());
    }
    assert_eq!(game.accounts, before);
}

#[test]
fn a_claim_whose_daily_closed_since_never_fails_the_entry_it_rides() {
    for late in [0, 1] {
        let day = 20_710;
        let mut game = Game::launched(day, SEED);
        let winner = Pubkey::new_unique();
        game.player(winner);
        assert!(game.send(&[game.enter(winner, day)]).program_result.is_ok());
        game.at(day, 600);
        assert!(game.settle(winner, day, 10, 5).program_result.is_ok());
        let sealed_on = day + 1 + late;
        game.at(sealed_on, 60);
        assert!(game
            .send(&[game.prepare(sealed_on), game.finalize(day, sealed_on)])
            .program_result
            .is_ok());
        let deadline = daily_claim_deadline(&game.state(day)).unwrap();
        let today = day_id_at(deadline).unwrap();
        game.at(today, 60);
        if !game.exists(&Game::daily(today)) {
            assert!(game.send(&[game.prepare(today)]).program_result.is_ok());
        }
        let position = game.position(winner, day, DailyBoardKind::Score).unwrap();
        let carried = [
            game.claim(winner, day, DailyBoardKind::Score, position),
            game.enter(winner, today),
        ];
        game.runtime.sysvars.clock.unix_timestamp = deadline - 1;
        let before = game.accounts.clone();
        assert!(game.send(&carried).program_result.is_ok());
        game.accounts = before;
        game.runtime.sysvars.clock.unix_timestamp = deadline + 1;
        assert!(game
            .send(&[game.close(day, Some(today))])
            .program_result
            .is_ok());
        let total = game.total();
        let profile: PlayerState = decode(&game.accounts[&player_fixture(winner).0]);
        let entered = game.send(&carried);
        assert!(
            entered.program_result.is_ok(),
            "sealed {late} day(s) late: {:?}",
            entered.program_result
        );
        let after: PlayerState = decode(&game.accounts[&player_fixture(winner).0]);
        assert_eq!(after.ladder_points, profile.ladder_points);
        assert_eq!(
            after.score_record.rewards_lamports,
            profile.score_record.rewards_lamports
        );
        assert_eq!(after.kredit_balance + 1, profile.kredit_balance);
        assert_eq!(game.state(today).entries_paid, 1);
        assert_eq!(game.total(), total);

        let stranger = Pubkey::new_unique();
        game.player(stranger);
        let mut forged = game.claim(winner, day, DailyBoardKind::Score, position);
        forged
            .accounts
            .iter_mut()
            .filter(|meta| meta.pubkey == winner && meta.is_signer)
            .for_each(|meta| meta.pubkey = stranger);
        let before = game.accounts.clone();
        assert!(game.send(&[forged]).program_result.is_err());
        assert!(game
            .send(&[game.claim(winner, today + 1, DailyBoardKind::Score, 0)])
            .program_result
            .is_err());
        assert_eq!(game.accounts, before);
    }
}

fn device_entry(game: &mut Game, day: u32) -> Ix {
    let entrant = Pubkey::new_unique();
    game.player(entrant);
    let device = game.caller;
    let token = session_token_address(entrant, device);
    let session = SessionTokenV2 {
        authority: entrant,
        target_program: zkube::ID,
        session_signer: device,
        fee_payer: entrant,
        valid_until: game.runtime.sysvars.clock.unix_timestamp + 600,
    };
    game.accounts.insert(
        token,
        serialized_account(
            &session,
            SessionTokenV2::LEN,
            session_keys::ID,
            ACCOUNT_LAMPORTS,
        ),
    );
    game.accounts.insert(device, system_account(1_000_000_000));
    let mut entry = game.enter(entrant, day);
    entry.accounts[9].pubkey = device;
    entry.accounts[11].pubkey = token;
    entry.accounts[12].pubkey = device;
    entry
}

#[test]
fn a_finalization_whose_predecessor_has_not_reached_it_never_fails_the_entry() {
    for prepare_today in [false, true] {
        let day = 20_710;
        let mut game = Game::launched(day, SEED);
        full_day(&mut game, day, 1_000_000_000_000);
        game.at(day + 1, 60);
        assert!(game.send(&[game.prepare(day + 1)]).program_result.is_ok());
        full_day(&mut game, day + 1, 0);
        let today = day + 2;
        game.at(today, 60);
        if !prepare_today {
            assert!(game.send(&[game.prepare(today)]).program_result.is_ok());
        }
        let entry = device_entry(&mut game, today);
        let mut transaction = if prepare_today {
            vec![game.prepare(today)]
        } else {
            vec![]
        };
        transaction.extend([game.finalize(day + 1, today), entry]);
        let (_, stated) = client_stated(&game, &[day + 1]);
        let total = game.total();
        let root = game.root();
        let (landed, used) = game.send_metered(&transaction, stated);
        println!("prepare={prepare_today}: landed={landed}, {used} of {stated} CU");
        assert!(landed, "prepare={prepare_today}: the entry must land");
        assert_eq!(game.state(today).entries_paid, 1);
        assert!(!game.state(day).finalized() && !game.state(day + 1).finalized());
        let after = game.root();
        assert_eq!(
            (after.last_daily_id, after.daily_root),
            (root.last_daily_id, root.daily_root)
        );
        assert_eq!(game.total(), total);
    }
}

#[test]
fn optional_cadence_survives_the_rollover_with_the_auditors_original_fields() {
    rollover_after_the_stated_limit(true);
}

fn retained_rows(game: &Game, day: u32) -> u32 {
    let state = game.state(day);
    let capacity = ARENA_BOARD_CAPACITY as u32;
    state.score_qualified_players.min(capacity) + state.theme_qualified_players.min(capacity)
}

fn client_stated(game: &Game, due: &[u32]) -> (usize, u64) {
    let (mut carried, mut limit) = (0, zkube_core::FINALIZATION_FOLLOWING_RESERVE_UNITS);
    for day in due {
        if !client_carries(game, *day) {
            break;
        }
        let next = limit + zkube_core::finalization_worst_case_units(retained_rows(game, *day));
        if next > zkube_core::TRANSACTION_COMPUTE_UNITS {
            break;
        }
        (carried, limit) = (carried + 1, next);
    }
    (carried, limit)
}

fn client_carries(game: &Game, day: u32) -> bool {
    let state = game.state(day);
    let now = game.runtime.sysvars.clock.unix_timestamp;
    let (_, closes, recovered) = day_window(day).unwrap();
    !state.finalized() && now >= closes && (state.resolved() || now >= recovered)
}

#[test]
fn an_entry_survives_growth_after_a_read_the_chain_clock_does_not_prove_finished() {
    for partial_claim in [false, true] {
        let old = 20_710;
        let day = old + 1;
        let pool = 100_000_000_000_000;
        let mut game = Game::unlaunched(old);
        game.accounts
            .insert(game.authority, system_account(pool * 3));
        assert!(game.send(&game.launch(old, pool)).program_result.is_ok());
        let winner = Pubkey::new_unique();
        game.player(winner);
        assert!(game.send(&[game.enter(winner, old)]).program_result.is_ok());
        assert!(game.settle(winner, old, 100, 5).program_result.is_ok());
        game.at(day, 60);
        assert!(game
            .send(&[game.prepare(day), game.finalize(old, day)])
            .program_result
            .is_ok());
        if partial_claim {
            assert!(game
                .send(&[game.claim(winner, old, DailyBoardKind::Theme, 0)])
                .program_result
                .is_ok());
        }
        let growing = old + 30;
        game.at(growing, 60);
        assert!(game.send(&[game.prepare(growing)]).program_result.is_ok());
        assert!(game
            .send(&[game.finalize(day, growing)])
            .program_result
            .is_ok());
        game.at(growing, 86_338);
        let small = 64u32;
        let mut snapshot = game.state(growing);
        snapshot.unique_players = small;
        snapshot.score_qualified_players = small;
        snapshot.theme_qualified_players = small;
        snapshot.entries_paid = u64::from(small);
        snapshot.entries_scored = u64::from(small);
        snapshot.ledger.next_pot_lamports = u64::from(small) * zkube_core::ENTRY_DAILY_LAMPORTS;
        let rent =
            anchor_lang::prelude::Rent::default().minimum_balance(8 + ArenaDaily::INIT_SPACE);
        game.accounts.insert(
            Game::daily(growing),
            serialized_account(
                &snapshot,
                8 + ArenaDaily::INIT_SPACE,
                zkube::ID,
                rent + snapshot.ledger.available_lamports().unwrap()
                    + snapshot.ledger.next_pot_lamports,
            ),
        );
        let rows = (0..small)
            .map(|rank| ranked_row(small, rank))
            .collect::<Vec<_>>();
        for kind in [DailyBoardKind::Score, DailyBoardKind::Theme] {
            let (key, account) = open_board(Game::daily(growing), growing, kind, &rows, small);
            game.accounts.insert(key, account);
        }
        assert_eq!(retained_rows(&game, growing), 128);
        assert!(!client_carries(&game, growing));
        assert_eq!(
            client_stated(&game, &[growing]),
            (0, zkube_core::FINALIZATION_FOLLOWING_RESERVE_UNITS)
        );
        full_day(&mut game, growing, 0);
        let grown = game.state(growing);
        game.accounts
            .get_mut(&Game::daily(growing))
            .unwrap()
            .lamports =
            rent + grown.ledger.available_lamports().unwrap() + grown.ledger.next_pot_lamports;
        let today = old + 31;
        game.at(today, 61);
        let entry = device_entry(&mut game, today);
        let built = [game.prepare(today), entry];
        let later = device_entry(&mut game, today);
        let total = game.total();
        let narrow = game.state(growing).ledger.available_lamports().unwrap();
        assert!(game
            .send(&[game.close(old, Some(growing))])
            .program_result
            .is_ok());
        assert!(game.state(growing).ledger.available_lamports().unwrap() > narrow);
        let (landed, used) =
            game.send_metered(&built, zkube_core::FINALIZATION_FOLLOWING_RESERVE_UNITS);
        assert!(landed && used <= zkube_core::FINALIZATION_FOLLOWING_RESERVE_UNITS);
        assert_eq!(game.state(today).entries_paid, 1);
        assert!(client_carries(&game, growing));
        assert_eq!(
            retained_rows(&game, growing),
            2 * ARENA_BOARD_CAPACITY as u32
        );
        let (carried, stated) = client_stated(&game, &[growing]);
        assert_eq!(carried, 1);
        let (landed, used) = game.send_metered(&[game.finalize(growing, today), later], stated);
        println!("partial_claim={partial_claim}: carried at final rows, {used} of {stated} CU");
        assert!(landed && used <= stated);
        assert!(game.state(growing).finalized());
        assert_eq!(game.state(today).entries_paid, 2);
        assert_eq!(game.total(), total);
    }
}

fn rollover_after_the_stated_limit(original_fields: bool) {
    for partial_claim in [false, true] {
        let old = 20_710;
        let day = old + 1;
        let pool = 100_000_000_000_000;
        let mut game = Game::unlaunched(old);
        game.accounts
            .insert(game.authority, system_account(pool * 3));
        assert!(game.send(&game.launch(old, pool)).program_result.is_ok());
        let winner = Pubkey::new_unique();
        game.player(winner);
        assert!(game.send(&[game.enter(winner, old)]).program_result.is_ok());
        assert!(game.settle(winner, old, 100, 5).program_result.is_ok());
        game.at(day, 60);
        assert!(game
            .send(&[game.prepare(day), game.finalize(old, day)])
            .program_result
            .is_ok());
        if partial_claim {
            assert!(game
                .send(&[game.claim(winner, old, DailyBoardKind::Theme, 0)])
                .program_result
                .is_ok());
        }
        full_day(&mut game, day, pool);
        let mut state = game.state(day);
        if original_fields {
            let qualified = ARENA_BOARD_CAPACITY as u32;
            state.unique_players = qualified;
            state.score_qualified_players = qualified;
            state.theme_qualified_players = qualified;
            state.entries_paid = u64::from(qualified);
            state.entries_scored = u64::from(qualified);
            state.ledger.next_pot_lamports =
                u64::from(qualified) * zkube_core::ENTRY_DAILY_LAMPORTS;
            let rows = (0..qualified)
                .map(|rank| ranked_row(qualified, rank))
                .collect::<Vec<_>>();
            for kind in [DailyBoardKind::Score, DailyBoardKind::Theme] {
                let (address, account) = open_board(Game::daily(day), day, kind, &rows, qualified);
                game.accounts.insert(address, account);
            }
        }
        let rent =
            anchor_lang::prelude::Rent::default().minimum_balance(8 + ArenaDaily::INIT_SPACE);
        game.accounts.insert(
            Game::daily(day),
            serialized_account(
                &state,
                8 + ArenaDaily::INIT_SPACE,
                zkube::ID,
                rent + state.ledger.available_lamports().unwrap() + state.ledger.next_pot_lamports,
            ),
        );
        game.at(day + 1, 60);
        assert!(game.send(&[game.prepare(day + 1)]).program_result.is_ok());
        full_day(&mut game, day + 1, 0);
        let today = old + 31;
        game.at(today, 61);
        assert_eq!(client_stated(&game, &[day, day + 1]).0, 1);
        let (_, stated) = client_stated(&game, &[day]);
        let (sealed, used) = game.send_metered(&[game.finalize(day, day + 1)], stated);
        assert!(sealed && used <= stated);
        let (carried, stated) = client_stated(&game, &[day + 1]);
        assert_eq!(carried, 1);
        let entry = device_entry(&mut game, today);
        let transaction = [game.prepare(today), game.finalize(day + 1, today), entry];
        let start = game.accounts.clone();
        let (simulated, simulated_units) = game.send_metered(&transaction, stated);
        assert!(simulated);
        game.accounts = start;
        let total = game.total();
        let narrow = game.state(day + 1).ledger.available_lamports().unwrap();
        assert!(game
            .send(&[game.close(old, Some(day + 1))])
            .program_result
            .is_ok());
        assert!(game.state(day + 1).ledger.available_lamports().unwrap() > narrow);
        let (landed, units) = game.send_metered(&transaction, stated);
        println!(
            "original_fields={original_fields} partial_claim={partial_claim}: stated {stated} CU, \
             simulated {simulated_units}, landed {units}"
        );
        assert!(
            landed,
            "the entry must land under the limit the client stated"
        );
        assert!(units <= stated);
        assert!(game.state(day + 1).finalized());
        assert_eq!(game.state(today).entries_paid, 1);
        assert_eq!(game.total(), total);
    }
}
