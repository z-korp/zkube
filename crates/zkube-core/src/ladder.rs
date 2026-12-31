const LN_FRACTION_BITS: u32 = 64;
const LN_2_Q64: u128 = 0xb172_17f7_d1cf_79ab;

pub const LADDER_QUALIFY_POINTS: u32 = 100;

const _: () = assert!(LADDER_QUALIFY_POINTS > 0);

pub(crate) const LADDER_TIER_POINT_THRESHOLDS: [u64; 5] = [0, 1_500, 7_000, 25_000, 60_000];

#[must_use]
pub fn ladder_tier_for_points(points: u64) -> u8 {
    LADDER_TIER_POINT_THRESHOLDS
        .iter()
        .rposition(|threshold| points >= *threshold)
        .and_then(|index| u8::try_from(index).ok())
        .unwrap_or(0)
}

#[must_use]
pub fn ladder_tier_floor(tier: u8) -> u64 {
    let index = usize::from(tier).min(LADDER_TIER_POINT_THRESHOLDS.len() - 1);
    LADDER_TIER_POINT_THRESHOLDS[index]
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum LadderError {
    InvalidRank,
}

pub fn ladder_points(qualified_entrants: u32, rank: u32) -> Result<u32, LadderError> {
    if qualified_entrants == 0 || rank == 0 || rank > qualified_entrants {
        return Err(LadderError::InvalidRank);
    }
    let log_ratio = fixed_ln_q64(qualified_entrants) - fixed_ln_q64(rank);
    u32::try_from((log_ratio * 50) >> LN_FRACTION_BITS).map_err(|_| LadderError::InvalidRank)
}

fn fixed_ln_q64(value: u32) -> u128 {
    debug_assert!(value > 0);
    let exponent = u128::from(31 - value.leading_zeros());
    let power = 1u128 << u32::try_from(exponent).expect("u32 exponent");
    let value = u128::from(value);
    let z = ((value - power) << LN_FRACTION_BITS) / (value + power);
    let z_squared = (z * z) >> LN_FRACTION_BITS;
    let mut term = z;
    let mut series = z;
    for divisor in (3u128..=49).step_by(2) {
        term = (term * z_squared) >> LN_FRACTION_BITS;
        series += term / divisor;
    }
    exponent * LN_2_Q64 + 2 * series
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::Value;

    #[test]
    fn committed_ladder_vectors_match_integer_ln() {
        let fixture: Value =
            serde_json::from_str(include_str!("../../../fixtures/ladder-points.json")).unwrap();
        assert_eq!(fixture["schemaVersion"], 1);
        assert_eq!(fixture["coreVersion"], crate::CORE_VERSION);
        for vector in fixture["vectors"].as_array().unwrap() {
            let qualified = u32::try_from(vector["qualifiedEntrants"].as_u64().unwrap()).unwrap();
            let rank = u32::try_from(vector["rank"].as_u64().unwrap()).unwrap();
            let expected = u32::try_from(vector["points"].as_u64().unwrap()).unwrap();
            assert_eq!(ladder_points(qualified, rank), Ok(expected));
        }
    }

    #[test]
    fn the_log_rank_half_still_reaches_far_less_of_a_large_field() {
        let qualified = 20_000;
        let paid = 1_176;
        assert!(ladder_points(qualified, paid).unwrap() > 0);
        assert!(ladder_points(qualified, paid + 1).is_ok());
        assert!(f64::from(paid) / f64::from(qualified) < 0.06);
    }

    #[test]
    fn the_tiers_are_spaced_against_what_a_daily_player_actually_earns() {
        let total_after = |days: u64| -> u64 { days * u64::from(LADDER_QUALIFY_POINTS * 2) };
        assert_eq!(ladder_tier_for_points(total_after(7)), 0);
        assert_eq!(ladder_tier_for_points(total_after(8)), 1);
        assert_eq!(ladder_tier_for_points(total_after(35)), 2);
        assert_eq!(ladder_tier_for_points(total_after(125)), 3);
        assert_eq!(ladder_tier_for_points(total_after(299)), 3);
        assert_eq!(ladder_tier_for_points(total_after(300)), 4);
    }

    #[test]
    fn rank_boundaries_are_checked() {
        assert_eq!(ladder_points(0, 0), Err(LadderError::InvalidRank));
        assert_eq!(ladder_points(30, 0), Err(LadderError::InvalidRank));
        assert_eq!(ladder_points(30, 31), Err(LadderError::InvalidRank));
        assert_eq!(ladder_points(30, 30), Ok(0));
    }

    #[test]
    #[allow(clippy::cast_precision_loss)]
    fn fixed_point_log_tracks_real_log_across_the_u32_domain() {
        const SCALE: f64 = 18_446_744_073_709_551_616.0;
        let samples = [
            1,
            2,
            3,
            7,
            30,
            255,
            1_536,
            5_000,
            65_535,
            1_000_000,
            u32::MAX,
        ];
        for value in samples {
            let actual = fixed_ln_q64(value) as f64 / SCALE;
            let expected = f64::from(value).ln();
            assert!((actual - expected).abs() <= 4.0e-15, "value={value}");
        }
    }
}
