use core::felt252_div;
use super::error::Error;


pub const Z: felt252 = 19;
pub const A: felt252 = 1;
pub const B: felt252 = 0x6f21413efbe40de150e596d72f7a8c5609ad26c15c915c1f4cdfcb99cee9e89;

pub fn sqrt_ratio(u: felt252, v: felt252, sqrt_ratio_hint: felt252) -> Result<(bool, felt252), Error> {
    let div = felt252_div(u, v.try_into().ok_or(Error::InvalidHint)?);
    let result = if sqrt_ratio_hint * sqrt_ratio_hint == div {
        Option::Some((true, sqrt_ratio_hint))
    } else if sqrt_ratio_hint * sqrt_ratio_hint == Z * div {
        Option::Some((false, sqrt_ratio_hint))
    } else {
        Option::None
    };
    result.ok_or(Error::InvalidHint)
}
