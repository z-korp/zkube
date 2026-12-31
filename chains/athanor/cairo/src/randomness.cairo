use core::num::traits::Pow;
use core::poseidon::poseidon_hash_span;
use crate::grid::{Grid, insert, row, segment, settle};

fn weights(tier: u32) -> [u32; 5] {
    match tier {
        0 => [25, 30, 25, 15, 5],
        1 => [22, 28, 25, 18, 7],
        2 => [20, 25, 25, 20, 10],
        3 => [18, 22, 24, 22, 14],
        4 => [16, 20, 22, 24, 18],
        5 => [14, 18, 20, 26, 22],
        6 => [12, 16, 18, 28, 26],
        _ => [10, 14, 16, 30, 30],
    }
}

fn draw(ref stream: u128) -> u32 {
    let n = stream % 65536;
    stream /= 65536;
    n.try_into().unwrap()
}

fn choose(roll: u32, weights: Span<u32>, limit: u32) -> u32 {
    let mut total = 0;
    for i in 0..limit + 1 {
        total += *weights[i];
    }
    let mut ticket = roll % total;
    let mut width = 0;
    while ticket >= *weights[width] {
        ticket -= *weights[width];
        width += 1;
    }
    width
}

pub fn generate(seed: felt252, domain: felt252, counter: u32, tier: u32) -> u32 {
    let hash: u256 = poseidon_hash_span(array![seed, domain, counter.into()].span()).into();
    let mut rolls = hash.low;
    let mut shuffle = hash.high;
    let table = weights(tier);
    let mut remaining = 8_u32;
    let mut gap = false;
    let mut pieces = array![];
    while remaining > 0 {
        let limit = if gap {
            remaining
        } else {
            remaining - 1
        };
        let width = choose(draw(ref rolls), table.span(), core::cmp::min(limit, 4));
        gap = gap || width == 0;
        remaining -= core::cmp::max(width, 1);
        pieces.append(width);
    }
    let mut bits = 0;
    let mut pool = pieces.span();
    while !pool.is_empty() {
        let index = draw(ref shuffle) % pool.len();
        let (block, stride) = segment(*pool[index]);
        bits = bits * stride + block;
        let mut next = array![];
        for i in 0..pool.len() {
            if i != index {
                next.append(*pool[i]);
            }
        }
        pool = next.span();
    }
    if bits == 0 {
        8_u32.pow((hash.high % 8).try_into().unwrap())
    } else {
        bits
    }
}

pub fn opening(seed: felt252, height: u32) -> Grid {
    let mut grid: Grid = Default::default();
    for i in 0_u32..16 {
        insert(ref grid, generate(seed, 'opening', i, 0));
        settle(ref grid);
        if row(grid, height - 1) != 0 {
            return grid;
        }
    }
    grid = Default::default();
    let hole: u256 = seed.into();
    let bits = 0x249249 - 8_u32.pow((hole.low % 8).try_into().unwrap());
    for _ in 0..height {
        insert(ref grid, bits);
    }
    grid
}
