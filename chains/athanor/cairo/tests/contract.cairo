use snforge_std::fs::{FileTrait, read_txt};
use snforge_std::{
    ContractClassTrait, DeclareResultTrait, EventSpyTrait, declare, spy_events, start_cheat_block_timestamp_global,
    start_cheat_caller_address, start_cheat_resource_bounds_global, start_cheat_signature_global,
    start_cheat_transaction_hash_global, start_cheat_transaction_version_global,
};
use starknet::{ContractAddress, ResourcesBounds};
use zkube_athanor::contract::{IZkubeDispatcher, IZkubeDispatcherTrait, State};

fn actor() -> ContractAddress {
    42.try_into().unwrap()
}

fn deploy() -> (IZkubeDispatcher, felt252) {
    let v = read_txt(@FileTrait::new("../vrf-verifier/tests/vectors.txt"));
    let class = *declare("Verifier").unwrap().contract_class().class_hash;
    let contract = declare("ZkubeAthanor").unwrap().contract_class();
    let (address, _) = contract.deploy(@array![class.into(), *v[1], *v[2]]).unwrap();
    start_cheat_caller_address(address, actor());
    start_cheat_block_timestamp_global(198000);
    start_cheat_transaction_version_global(3);
    start_cheat_resource_bounds_global(
        array![
            ResourcesBounds { resource: 'L1_GAS', max_amount: 0, max_price_per_unit: 0 },
            ResourcesBounds { resource: 'L2_GAS', max_amount: 1200000000, max_price_per_unit: 0 },
            ResourcesBounds { resource: 'L1_DATA', max_amount: 0, max_price_per_unit: 0 },
        ]
            .span(),
    );
    start_cheat_transaction_hash_global(*v[3]);
    start_cheat_signature_global(
        array![1, 2, 3, realms_vrf_verifier::STAMP_TAG, *v[4], *v[5], *v[6], *v[7], *v[8]].span(),
    );
    (IZkubeDispatcher { contract_address: address }, *v[9])
}

fn rejected(game: IZkubeDispatcher, word: felt252) {
    let result = starknet::syscalls::call_contract_syscall(
        game.contract_address, selector!("replay_daily"), array![1, 1, word].span(),
    );
    assert!(result.is_err());
}

#[test]
fn verified_seed_to_score_and_herald() {
    let (game, expected) = deploy();
    let mut spy = spy_events();
    game.daily_seed(2);
    let open = game.run(actor(), 1);
    assert!(open.seed == expected && open.state == State::Open);
    assert!(game.profile(actor()).active_run_id == 1);
    let events = spy.get_events();
    let (_, event) = events.events.at(0);
    assert!(event.keys.span() == array![selector!("RowSet"), 1, 'ZkubeRun'].span());
    assert!(event.data.span() == array![2, 1, 42, 6, 2, expected, 0, 0, 0, 0].span());
    rejected(game, 1);
    rejected(game, 4096 + 22);
    start_cheat_caller_address(game.contract_address, 43.try_into().unwrap());
    rejected(game, 22);
    start_cheat_caller_address(game.contract_address, actor());
    assert!(game.run(actor(), 1).state == State::Open && game.best(2, actor()).run_id == 0);
    let board = game.preview(open.seed, open.day_id, array![22].span());
    game.replay_daily(1, array![22].span());
    let run = game.run(actor(), 1);
    let profile = game.profile(actor());
    let best = game.best(2, actor());
    assert!(board.score == run.score && board.theme == best.theme_score && board.charges == 1);
    assert!(run.state == State::Settled && run.moves == 1 && run.score == 3 && run.max_combo == 2);
    assert!(profile.active_run_id == 0 && profile.next_run_id == 2 && profile.best_daily_score == 3);
    assert!(best.run_id == 1 && best.best_score == 3 && best.theme_score == 1 && best.settled_at == 198000);
    rejected(game, 22);
    game.daily_seed(2);
    game.replay_daily(2, array![2048].span());
    assert!(game.best(2, actor()).run_id == 1 && game.profile(actor()).best_daily_score == 3);
}

#[test]
fn bad_stamp_cannot_open() {
    let (game, _) = deploy();
    start_cheat_transaction_hash_global(0);
    let result = starknet::syscalls::call_contract_syscall(
        game.contract_address, selector!("daily_seed"), array![2].span(),
    );
    assert!(result.is_err() && game.profile(actor()).active_run_id == 0);
}

#[test]
fn campaign_merge_survives_emblem_and_resync() {
    let (game, _) = deploy();
    let high = 0xc0000000000000000000000000000000000000000000000000;
    game.replay_campaign(high + 3);
    game.set_featured_emblem(12, 4);
    game.replay_campaign(9);
    game.replay_campaign(9);
    let profile = game.profile(actor());
    assert!(profile.campaign_stars == high + 11);
    assert!(profile.featured_emblem == 12 && profile.featured_frame_tier == 4);
}

#[test]
fn hundred_action_daily() {
    let (game, _) = deploy();
    game.daily_seed(2);
    let moves = array![
        110, 96, 15, 0, 25, 72, 25, 23, 28, 8, 16, 0, 10, 24, 1048, 0, 53, 48, 0, 0, 24, 32, 49, 0, 40, 8, 5, 1112, 9,
        21, 53, 56, 46, 14, 28, 0, 101, 8, 1048, 1048, 0, 0, 0, 1049, 0, 0, 0, 1048, 24, 70, 48, 26, 8, 32, 44, 34, 48,
        1048, 0, 41, 0, 1049, 1048, 0, 0, 32, 0, 52, 1, 48, 56, 97, 48, 16, 1049, 0, 0, 35, 6, 26, 24, 132, 1048, 0, 8,
        0, 28, 3, 72, 19, 10, 106, 1, 8, 16, 1112, 3, 8, 44, 48,
    ];
    assert!(moves.len() == 100);
    game.replay_daily(1, moves.span());
    let best = game.best(2, actor());
    assert!(best.best_score == 167 && best.theme_score == 15);
    assert!(game.run(actor(), 1).moves == 88);
}
