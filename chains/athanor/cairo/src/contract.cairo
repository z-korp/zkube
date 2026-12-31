use starknet::ContractAddress;

#[derive(Copy, Drop, Serde, starknet::Store)]
pub struct PlayerProfile {
    pub next_run_id: u64,
    pub active_run_id: u64,
    pub campaign_stars: felt252,
    pub featured_emblem: u8,
    pub featured_frame_tier: u8,
    pub best_daily_score: u32,
    pub ladder_points: u32,
}

#[derive(Copy, Drop, Serde, PartialEq, starknet::Store)]
pub enum State {
    #[default]
    Open,
    Settled,
}

#[derive(Copy, Drop, Serde, starknet::Store)]
pub struct ZkubeRun {
    pub day_id: u32,
    pub seed: felt252,
    pub state: State,
    pub score: u32,
    pub moves: u8,
    pub max_combo: u8,
}

#[derive(Copy, Drop, Serde, starknet::Store)]
pub struct DailyBest {
    pub best_score: u32,
    pub theme_score: u32,
    pub run_id: u64,
    pub settled_at: u64,
}

#[derive(Copy, Drop, Serde)]
pub struct Board {
    pub grid: felt252,
    pub preview: u32,
    pub score: u32,
    pub theme: u32,
    pub pressure: u32,
    pub guardian: u32,
    pub charges: u32,
    pub rerolls: u32,
    pub streak: u32,
    pub finished: bool,
}

#[starknet::interface]
pub trait IZkube<T> {
    fn daily_seed(ref self: T, day_id: u32);
    fn replay_daily(ref self: T, run_id: u64, moves: Span<u32>);
    fn replay_campaign(ref self: T, packed_stars: felt252);
    fn set_featured_emblem(ref self: T, emblem_id: u8, frame_tier: u8);
    fn preview(self: @T, seed: felt252, day_id: u32, moves: Span<u32>) -> Board;
    fn profile(self: @T, actor: ContractAddress) -> PlayerProfile;
    fn run(self: @T, actor: ContractAddress, run_id: u64) -> ZkubeRun;
    fn best(self: @T, day_id: u32, actor: ContractAddress) -> DailyBest;
}

fn merge_stars(current: felt252, incoming: felt252) -> felt252 {
    let mut a: u256 = current.into();
    let mut b: u256 = incoming.into();
    let mut result = 0;
    let mut place = 1;
    for _ in 0_u32..100 {
        let stars: felt252 = core::cmp::max(a % 4, b % 4).try_into().unwrap();
        result += stars * place;
        place *= 4;
        a /= 4;
        b /= 4;
    }
    assert!(b == 0, "extra levels");
    result
}

#[starknet::contract]
pub mod ZkubeAthanor {
    use realms_vrf_verifier::vendor::ecvrf::Point;
    use realms_vrf_verifier::{IVrfVerifierDispatcherTrait, IVrfVerifierLibraryDispatcher};
    use starknet::storage::{
        Map, StorageMapReadAccess, StorageMapWriteAccess, StoragePointerReadAccess, StoragePointerWriteAccess,
    };
    use starknet::{ClassHash, ContractAddress, get_block_timestamp, get_caller_address};
    use crate::simulation::replay;
    use super::{Board, DailyBest, PlayerProfile, State, ZkubeRun, merge_stars};

    #[storage]
    struct Storage {
        verifier: ClassHash,
        key: (felt252, felt252),
        profiles: Map<ContractAddress, PlayerProfile>,
        runs: Map<(ContractAddress, u64), ZkubeRun>,
        scores: Map<(u32, ContractAddress), DailyBest>,
    }

    #[event]
    #[derive(Drop, starknet::Event)]
    enum Event {
        RowSet: RowSet,
    }

    #[derive(Drop, starknet::Event)]
    pub struct RowSet {
        #[key]
        pub version: u8,
        #[key]
        pub model: felt252,
        pub keys: Span<felt252>,
        pub values: Span<felt252>,
    }

    #[constructor]
    fn constructor(ref self: ContractState, verifier: ClassHash, key: Point) {
        self.verifier.write(verifier);
        self.key.write((key.x, key.y));
    }

    fn emit_row<T, +Serde<T>, +Drop<T>>(ref self: ContractState, model: felt252, keys: Array<felt252>, value: T) {
        let mut values = array![];
        value.serialize(ref values);
        self.emit(RowSet { version: 1, model, keys: keys.span(), values: values.span() });
    }

    fn save_profile(ref self: ContractState, actor: ContractAddress, mut profile: PlayerProfile) {
        profile.next_run_id = core::cmp::max(profile.next_run_id, 1);
        self.profiles.write(actor, profile);
        emit_row(ref self, 'PlayerProfile', array![actor.into()], profile);
    }

    fn save_run(ref self: ContractState, actor: ContractAddress, id: u64, run: ZkubeRun) {
        self.runs.write((actor, id), run);
        emit_row(ref self, 'ZkubeRun', array![id.into(), actor.into()], run);
    }

    fn update_best(ref self: ContractState, actor: ContractAddress, id: u64, run: ZkubeRun, theme: u32) {
        let mut best = self.scores.read((run.day_id, actor));
        if best.run_id == 0 || run.score > best.best_score {
            best.best_score = run.score;
            best.run_id = id;
            best.settled_at = get_block_timestamp();
        } else if theme <= best.theme_score {
            return;
        }
        best.theme_score = core::cmp::max(best.theme_score, theme);
        self.scores.write((run.day_id, actor), best);
        emit_row(ref self, 'DailyBest', array![run.day_id.into(), actor.into()], best);
    }

    fn today() -> u32 {
        ((get_block_timestamp() - 25200) / 86400).try_into().unwrap()
    }

    #[abi(embed_v0)]
    impl Actions of super::IZkube<ContractState> {
        fn daily_seed(ref self: ContractState, day_id: u32) {
            assert!(day_id == today(), "wrong day");
            let actor = get_caller_address();
            let mut profile = self.profiles.read(actor);
            assert!(profile.active_run_id == 0, "already active");
            let (x, y) = self.key.read();
            let seed = IVrfVerifierLibraryDispatcher { class_hash: self.verifier.read() }
                .verify(Point { x, y }, 1200000000);
            let id = core::cmp::max(profile.next_run_id, 1);
            let run = ZkubeRun { day_id, seed, state: State::Open, score: 0, moves: 0, max_combo: 0 };
            profile.active_run_id = id;
            profile.next_run_id = id + 1;
            save_run(ref self, actor, id, run);
            save_profile(ref self, actor, profile);
        }

        fn replay_daily(ref self: ContractState, run_id: u64, moves: Span<u32>) {
            let actor = get_caller_address();
            let mut profile = self.profiles.read(actor);
            assert!(run_id != 0 && profile.active_run_id == run_id, "not active");
            let mut run = self.runs.read((actor, run_id));
            assert!(run.state == State::Open, "settled");
            assert!(!moves.is_empty(), "empty replay");
            let game = replay(run.seed, run.day_id, moves);
            run.state = State::Settled;
            run.score = game.score;
            run.moves = game.moves;
            run.max_combo = game.max_combo;
            profile.active_run_id = 0;
            profile.best_daily_score = core::cmp::max(profile.best_daily_score, run.score);
            save_run(ref self, actor, run_id, run);
            update_best(ref self, actor, run_id, run, game.theme);
            save_profile(ref self, actor, profile);
        }

        fn replay_campaign(ref self: ContractState, packed_stars: felt252) {
            let actor = get_caller_address();
            let mut profile = self.profiles.read(actor);
            profile.campaign_stars = merge_stars(profile.campaign_stars, packed_stars);
            save_profile(ref self, actor, profile);
        }

        fn set_featured_emblem(ref self: ContractState, emblem_id: u8, frame_tier: u8) {
            let actor = get_caller_address();
            let mut profile = self.profiles.read(actor);
            profile.featured_emblem = emblem_id;
            profile.featured_frame_tier = frame_tier;
            save_profile(ref self, actor, profile);
        }

        fn preview(self: @ContractState, seed: felt252, day_id: u32, moves: Span<u32>) -> Board {
            let game = replay(seed, day_id, moves);
            Board {
                grid: crate::grid::pack_grid(game.grid),
                preview: game.preview,
                score: game.score,
                theme: game.theme,
                pressure: game.pressure,
                guardian: game.guardian,
                charges: game.charges,
                rerolls: game.rerolls,
                streak: game.streak,
                finished: game.finished,
            }
        }

        fn profile(self: @ContractState, actor: ContractAddress) -> PlayerProfile {
            self.profiles.read(actor)
        }

        fn run(self: @ContractState, actor: ContractAddress, run_id: u64) -> ZkubeRun {
            self.runs.read((actor, run_id))
        }

        fn best(self: @ContractState, day_id: u32, actor: ContractAddress) -> DailyBest {
            self.scores.read((day_id, actor))
        }
    }
}
