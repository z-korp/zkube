const HALF: u128 = 0x1000000000000000000000000000000;
const BASE: u128 = 0x1000000;

#[derive(Copy, Drop, PartialEq, Default)]
pub struct Grid {
    low: u128,
    high: u128,
}

pub fn pack_grid(grid: Grid) -> felt252 {
    grid.low.into() + grid.high.into() * HALF.into()
}

pub fn unpack_grid(packed: felt252) -> Grid {
    let n: u256 = packed.into();
    let base: u256 = HALF.into();
    let grid = Grid { low: (n % base).try_into().unwrap(), high: (n / base).try_into().unwrap() };
    assert!(grid.high < HALF, "grid overflow");
    for r in 0_u32..10 {
        let mut bits = row(grid, r);
        while bits != 0 {
            let width = bits % 8;
            let (block, stride) = segment(width);
            assert!(bits % stride == block, "split block");
            bits /= stride;
        };
    }
    grid
}

fn factor(r: u32) -> u128 {
    assert!(r < 10, "bad row");
    match r % 5 {
        0 => 1,
        1 => BASE,
        2 => BASE * BASE,
        3 => BASE * BASE * BASE,
        _ => BASE * BASE * BASE * BASE,
    }
}

pub fn row(grid: Grid, r: u32) -> u32 {
    let half = if r < 5 {
        grid.low
    } else {
        grid.high
    };
    ((half / factor(r)) % BASE).try_into().unwrap()
}

fn set_row(ref grid: Grid, r: u32, bits: u32) {
    let old: u128 = row(grid, r).into();
    let scale = factor(r);
    let next: u128 = bits.into();
    if r < 5 {
        grid.low = grid.low - old * scale + next * scale;
    } else {
        grid.high = grid.high - old * scale + next * scale;
    }
}

fn column(c: u32) -> u32 {
    match c {
        0 => 1,
        1 => 8,
        2 => 64,
        3 => 512,
        4 => 4096,
        5 => 32768,
        6 => 262144,
        7 => 2097152,
        _ => panic!("bad column"),
    }
}

pub fn segment(width: u32) -> (u32, u32) {
    match width {
        0 => (0, 8),
        1 => (1, 8),
        2 => (18, 64),
        3 => (219, 512),
        4 => (2340, 4096),
        _ => panic!("bad width"),
    }
}

pub fn cell(grid: Grid, r: u32, c: u32) -> u32 {
    row(grid, r) / column(c) % 8
}

pub fn set_cell(ref grid: Grid, r: u32, c: u32, width: u32) {
    assert!(width <= 4, "bad width");
    let scale = column(c);
    let bits = row(grid, r);
    set_row(ref grid, r, bits - (bits / scale % 8) * scale + width * scale);
}

fn block_start(bits: u32, c: u32) -> u32 {
    let mut start = 0;
    loop {
        let width = bits / column(start) % 8;
        let end = start + core::cmp::max(width, 1);
        if end > c {
            assert!(width > 0, "empty selection");
            break start;
        }
        start = end;
    }
}

pub fn slide(ref grid: Grid, r: u32, start: u32, dest: u32) {
    let bits = row(grid, r);
    assert!(block_start(bits, start) == start, "inside block");
    let width = cell(grid, r, start);
    assert!(dest + width <= 8, "outside grid");
    let (block, stride) = segment(width);
    let rest = bits - block * column(start);
    let target = column(dest);
    assert!(rest / target % stride == 0, "occupied");
    set_row(ref grid, r, rest + block * target);
}

pub fn bonus(ref grid: Grid, kind: u32, r: u32, c: u32) {
    let size = cell(grid, r, c);
    assert!(size > 0, "empty selection");
    match kind {
        1 => {
            let bits = row(grid, r);
            let (block, _) = segment(size);
            set_row(ref grid, r, bits - block * column(block_start(bits, c)));
        },
        2 => {
            for i in 0_u32..10 {
                for j in 0_u32..8 {
                    if cell(grid, i, j) == size {
                        set_cell(ref grid, i, j, 0);
                    }
                };
            };
        },
        3 => set_row(ref grid, r, 0),
        _ => panic!("bad bonus"),
    }
}

pub fn full(grid: Grid) -> bool {
    row(grid, 9) != 0
}

pub fn insert(ref grid: Grid, bits: u32) {
    assert!(!full(grid) && bits < 0x1000000, "overflow");
    grid.high = grid.high * BASE + grid.low / (HALF / BASE);
    grid.low = grid.low % (HALF / BASE) * BASE + bits.into();
}

fn gravity(ref grid: Grid) {
    for r in 1_u32..10 {
        let mut bits = row(grid, r);
        let mut scale = 1;
        while bits != 0 {
            let width = bits % 8;
            let (block, stride) = segment(width);
            if width > 0 {
                let mut target = r;
                while target > 0 && row(grid, target - 1) / scale % stride == 0 {
                    target -= 1;
                }
                if target != r {
                    let moved = block * scale;
                    let source = row(grid, r) - moved;
                    let landing = row(grid, target) + moved;
                    set_row(ref grid, r, source);
                    set_row(ref grid, target, landing);
                }
            }
            scale *= stride;
            bits /= stride;
        };
    };
}

pub fn settle(ref grid: Grid) -> u32 {
    let mut lines = 0;
    loop {
        gravity(ref grid);
        let before = lines;
        for r in 0_u32..10 {
            let bits = row(grid, r);
            let occupied = bits | (bits / 2) | (bits / 4);
            if (occupied & 0x249249) == 0x249249 {
                set_row(ref grid, r, 0);
                lines += 1;
            }
        }
        if lines == before {
            break lines;
        }
    }
}
