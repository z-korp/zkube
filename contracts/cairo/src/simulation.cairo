use crate::grid::{Grid, bonus, full, insert, pack_grid, settle, slide};
use crate::randomness::{generate, opening};

pub const DAILY_MAX_MOVES: u32 = 100;
pub const PRESSURE_STEP: u32 = 15;

#[derive(Copy, Drop, Default)]
pub struct Game {
    pub grid: Grid,
    pub preview: u32,
    pub score: u32,
    pub theme: u32,
    pub pressure: u32,
    pub moves: u8,
    pub max_combo: u8,
    pub streak: u32,
    pub lines: u32,
    pub guardian: u32,
    pub charges: u32,
    pub rerolls: u32,
    pub finished: bool,
}

pub fn start(seed: felt252, day: u32) -> Game {
    let guardian = day % 3 + 1;
    Game {
        grid: opening(seed, if guardian == 1 {
            6
        } else {
            4
        }),
        preview: generate(seed, 'preview', 0, 0),
        guardian,
        rerolls: 1,
        ..Default::default(),
    }
}

fn triangular(lines: u32) -> u32 {
    lines * (lines + 1) / 2
}

pub fn points(pressure: u32, first: u32, total: u32) -> u32 {
    let multiplier = 100 + 50 * (pressure / PRESSURE_STEP);
    let before = triangular(first);
    before * multiplier / 100 + (triangular(total) - before) * multiplier / 100
}

fn reward_slide(ref game: Game, lines: u32) {
    game.streak = if lines > 0 {
        game.streak + 1
    } else {
        0
    };
    if lines > 1 {
        game.max_combo = core::cmp::max(game.max_combo, lines.try_into().unwrap());
        game.theme += 1;
    }
    let earned = match game.guardian {
        2 => (game.lines + lines) / 8 - game.lines / 8,
        1 => if game.streak == 3 {
            1
        } else {
            0
        },
        _ => if lines >= 2 {
            1
        } else {
            0
        },
    };
    game.lines += lines;
    game.charges = core::cmp::min(game.charges + earned, 3);
}

pub fn play(ref game: Game, seed: felt252, counter: u32, action: u32) {
    assert!(!game.finished && counter <= DAILY_MAX_MOVES, "run over");
    let tag = action / 1024;
    let r = action / 64 % 16;
    let a = action / 8 % 8;
    let b = action % 8;
    if tag == 2 {
        assert!(action == 2048 && game.rerolls > 0, "invalid reroll");
        game.rerolls -= 1;
        game.preview = generate(seed, 'reroll', counter, game.pressure / PRESSURE_STEP);
        return;
    }
    if tag == 0 {
        slide(ref game.grid, r, a, b);
        game.moves += 1;
    } else {
        assert!(tag == 1 && a == game.guardian && game.charges > 0, "invalid bonus");
        game.charges -= 1;
        bonus(ref game.grid, a, r, b);
    }
    let first = settle(ref game.grid);
    let mut lines = first;
    if tag == 0 {
        game.finished = full(game.grid);
        if !game.finished {
            insert(ref game.grid, game.preview);
            lines += settle(ref game.grid);
        }
        reward_slide(ref game, lines);
    }
    game.score += points(game.pressure, first, lines);
    game.pressure += triangular(lines);
    let tier = game.pressure / PRESSURE_STEP;
    let cleared = pack_grid(game.grid) == 0;
    if cleared {
        game.rerolls = core::cmp::min(game.rerolls + 1, 3);
        insert(ref game.grid, generate(seed, 'continuation', counter, tier));
    }
    if !game.finished && (tag == 0 || cleared) {
        game.preview = generate(seed, 'preview', counter, tier);
    }
}

pub fn replay(seed: felt252, day: u32, moves: Span<u32>) -> Game {
    assert!(moves.len() <= DAILY_MAX_MOVES, "invalid length");
    let mut game = start(seed, day);
    for i in 0..moves.len() {
        play(ref game, seed, i + 1, *moves[i]);
    }
    game.finished = game.finished || moves.len() == DAILY_MAX_MOVES;
    game
}
