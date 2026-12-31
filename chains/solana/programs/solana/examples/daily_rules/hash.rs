
pub fn prepared(day_id: u32) -> [u8; 32] {
    let (realm, objective) = zkube_core::daily_pair(day_id);
    let rules = zkube_core::REALM_RULES[usize::from(realm - 1)];
    zkube_core::daily_rules_hash(day_id, rules.guardian, rules.starting_height, objective).0
}
