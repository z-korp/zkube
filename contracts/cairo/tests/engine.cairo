use zkube_athanor::grid::{Grid, bonus, cell, full, insert, pack_grid, row, set_cell, settle, slide, unpack_grid};
use zkube_athanor::randomness::generate;
use zkube_athanor::simulation::{Game, play, points, replay, start};

#[test]
fn eighty_cells_round_trip() {
    let mut grid: Grid = Default::default();
    for r in 0_u32..10 {
        for c in 0_u32..8 {
            set_cell(ref grid, r, c, if c < 4 {
                1
            } else {
                4
            });
        }
    }
    let encoded = pack_grid(grid);
    let restored = unpack_grid(encoded);
    assert!(full(restored) && restored == grid);
    for r in 0_u32..10 {
        for c in 0_u32..8 {
            assert!(cell(restored, r, c) == if c < 4 {
                1
            } else {
                4
            });
        }
    }
}

#[test]
fn adjacent_twins_slide_as_individual_blocks() {
    let mut grid = unpack_grid(18 + 18 * 64);
    slide(ref grid, 0, 2, 6);
    assert!(row(grid, 0) == 18 + 18 * 262144);
}

#[test]
#[should_panic(expected: "occupied")]
fn occupied_target() {
    let mut grid = unpack_grid(9);
    slide(ref grid, 0, 0, 1);
}

#[test]
#[should_panic(expected: "inside block")]
fn interior_start() {
    let mut grid = unpack_grid(18);
    slide(ref grid, 0, 1, 2);
}

#[test]
fn gravity_and_cascades() {
    let mut grid = unpack_grid(1 + 18 * 0x1000000000000);
    assert!(settle(ref grid) == 0);
    assert!(row(grid, 1) == 18);
    let mut cascade: Grid = Default::default();
    insert(ref cascade, 0x249248);
    insert(ref cascade, 0x249249);
    insert(ref cascade, 1);
    assert!(settle(ref cascade) == 2 && pack_grid(cascade) == 0);
}

#[test]
fn guardians_target_block_width_and_row() {
    let mut grid = unpack_grid(1 + 18 * 8 + 18 * 512 + 18 * 0x1000000);
    bonus(ref grid, 1, 0, 4);
    assert!(row(grid, 0) == 145);
    bonus(ref grid, 2, 0, 2);
    assert!(pack_grid(grid) == 1);
    bonus(ref grid, 3, 0, 0);
    assert!(pack_grid(grid) == 0);
}

#[test]
fn score_rounds_each_phase() {
    assert!(points(14, 1, 3) == 6);
    assert!(points(15, 1, 3) == 8);
    assert!(points(30, 1, 3) == 12);
    assert!(points(150, 0, 3) == 36);
}

#[test]
fn combo_earns_wave_and_clear_restores_reroll() {
    let mut game = Game { grid: unpack_grid(0x249249 * 0x1000001), guardian: 3, preview: 1, ..Default::default() };
    play(ref game, 9, 1, 0);
    assert!(game.score == 3 && game.theme == 1 && game.charges == 1 && game.max_combo == 2);
    play(ref game, 9, 2, 1048);
    assert!(game.rerolls == 1 && game.charges == 0 && game.moves == 1);
    assert!(row(game.grid, 0) == generate(9, 'continuation', 2, 0));
    play(ref game, 9, 3, 2048);
    assert!(game.rerolls == 0 && game.preview == generate(9, 'reroll', 3, 0));
}

#[test]
#[should_panic(expected: "invalid length")]
fn over_limit() {
    let mut actions = array![];
    for _ in 0_u32..101 {
        actions.append(0);
    }
    replay(1, 0, actions.span());
}

#[test]
#[should_panic(expected: "invalid reroll")]
fn double_reroll() {
    replay(1, 0, array![2048, 2048].span());
}

#[test]
fn opening_fixture() {
    let game = start(0x730ad76f87e0a8202f637e9a81f386e0ba4538e7d793859d7dda4df633386a6, 2);
    assert!(pack_grid(game.grid) == 33932168021107076495833151049 && game.preview == 7185472);
    assert!(row(game.grid, 3) != 0);
}

#[test]
fn tenth_row_is_playable_until_insertion_fails() {
    let mut grid: Grid = Default::default();
    for _ in 0_u32..10 {
        insert(ref grid, 1);
    }
    let mut game = Game { grid, preview: 1, ..Default::default() };
    play(ref game, 3, 1, 0);
    assert!(game.finished && game.moves == 1 && game.grid == grid);
}

#[test]
fn streak_and_line_thresholds_earn_charges() {
    for guardian in 1_u32..3 {
        let mut game = Game {
            guardian, lines: 7, streak: 2, grid: unpack_grid(0x249249), preview: 1, ..Default::default(),
        };
        play(ref game, 1, 1, 0);
        assert!(game.charges == 1 && game.streak == 3 && game.lines == 8);
    }
}
