#![forbid(unsafe_code)]

mod art_catalog;
mod captions;
mod native_client;
mod native_fixtures;
mod pictograms;
mod realms;
mod skins;
mod words;

use std::{fmt::Write as _, fs, path::PathBuf, process::ExitCode};

use clap::{Parser, Subcommand};
use serde::{Deserialize, Serialize};
use zkube_core::{
    ARENA_ENTRY_LAMPORTS, Bonus, CAMPAIGN_TARGET_LADDER, Constraint, ConstraintKind,
    DAILY_MAX_MOVES, DAILY_PAIR_COUNT, DAILY_REWARD_CLAIM_WINDOW_SECONDS, ENTRY_DAILY_LAMPORTS,
    ENTRY_OPERATOR_LAMPORTS, Guardian, PLAYER_STATE_ACCOUNT_VERSION, PRESSURE_STEP,
    PROTOCOL_ACCOUNT_VERSION, RunRules, SECONDS_PER_DAY, SOL_PAYOUT_UNIT_LAMPORTS,
};

const FIXTURE: &str = "fixtures/campaign-catalog.json";
const CAMPAIGN_MIN_ADJACENT_WEIGHT_TV_PERCENT: u16 = 5;

#[derive(Parser)]
#[command(
    name = "zkube-codegen",
    about = "Validate and generate zKube backend artifacts"
)]
struct Cli {
    #[command(subcommand)]
    command: Command,

    #[arg(long, default_value = ".")]
    root: PathBuf,
}

#[derive(Subcommand)]
enum Command {
    Generate,
    Check,
}

#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
struct CampaignCatalog {
    schema_version: u32,
    content_version: u32,
    difficulty_weights: Vec<[u16; 5]>,
    maps: Vec<CampaignMap>,
}

#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
struct CampaignMap {
    map_id: u8,
    rules: [u16; 4],
    levels: Vec<EncodedLevel>,
}

type EncodedLevel = (u8, [u8; 3], [u8; 3]);

fn main() -> ExitCode {
    match run(&Cli::parse()) {
        Ok(message) => {
            println!("{message}");
            ExitCode::SUCCESS
        }
        Err(error) => {
            eprintln!("zkube-codegen: {error}");
            ExitCode::FAILURE
        }
    }
}

fn run(cli: &Cli) -> Result<String, String> {
    let fixture_path = cli.root.join(FIXTURE);
    let source = fs::read_to_string(&fixture_path)
        .map_err(|error| format!("cannot read {}: {error}", fixture_path.display()))?;
    let catalog: CampaignCatalog = serde_json::from_str(&source)
        .map_err(|error| format!("invalid {}: {error}", fixture_path.display()))?;
    validate_catalog(&catalog)?;
    if !earn_rules_are_this_cores(&catalog) {
        let table = "crates/zkube-core/src/realm_rules.generated.rs";
        if matches!(cli.command, Command::Generate) {
            fs::write(cli.root.join(table), render_realm_rules_rust(&catalog))
                .map_err(|error| error.to_string())?;
            return Err(format!(
                "the earn rules changed: {table} is written; run generate again so the fixtures are played with it"
            ));
        }
        return Err(format!(
            "{table} is stale; run `NO_DNA=1 cargo run -p zkube-codegen -- generate`"
        ));
    }
    let mut outputs = native_client::outputs(&catalog)?;
    let art_source = fs::read_to_string(cli.root.join("assets/catalog.json"))
        .map_err(|error| error.to_string())?;
    let mut words = words::Words::load(&cli.root)?;
    outputs.push((
        "assets/theme-catalog.generated.json",
        art_catalog::render(&catalog, &art_source, &cli.root, &mut words)?,
    ));
    outputs.extend([
        ("apps/unity/Assets/ZKube/Generated/Words.g.cs", words.csharp()),
        (
            "apps/unity/Assets/ZKube/Generated/SkinSlots.g.cs",
            skins::csharp(),
        ),
        (
            "crates/zkube-core/src/realm_rules.generated.rs",
            render_realm_rules_rust(&catalog),
        ),
        (
            "crates/zkube-core/src/tier_weights.generated.rs",
            render_tier_weights_rust(&catalog),
        ),
        (
            "chains/solana/services/src/protocolVersions.generated.ts",
            render_protocol_constants(&catalog),
        ),
    ]);
    for (relative, content) in outputs {
        let path = cli.root.join(relative);
        match cli.command {
            Command::Generate => {
                if let Some(parent) = path.parent() {
                    fs::create_dir_all(parent).map_err(|error| error.to_string())?;
                }
                fs::write(&path, content).map_err(|error| error.to_string())?;
            }
            Command::Check => {
                let actual = fs::read_to_string(&path)
                    .map_err(|error| format!("cannot read {}: {error}", path.display()))?;
                if actual != content {
                    return Err(format!(
                        "{} is stale; run `NO_DNA=1 cargo run -p zkube-codegen -- generate`",
                        path.display()
                    ));
                }
            }
        }
    }
    Ok(
        "Campaign catalog, Daily rules, native fixtures and shared protocol constants are current"
            .into(),
    )
}

fn validate_catalog(catalog: &CampaignCatalog) -> Result<(), String> {
    if catalog.schema_version != 1 || catalog.content_version != zkube_core::CATALOG_VERSION {
        return Err(format!(
            "Campaign catalog requires schemaVersion 1 and contentVersion {}",
            zkube_core::CATALOG_VERSION
        ));
    }
    if catalog.difficulty_weights.len() != 8 {
        return Err("difficultyWeights must contain exactly eight tiers".into());
    }
    for (index, weights) in catalog.difficulty_weights.iter().enumerate() {
        if weights.iter().map(|value| u32::from(*value)).sum::<u32>() != 100
            || weights.iter().all(|value| *value == 0)
        {
            return Err(format!(
                "difficulty tier {index} must be playable and sum to 100"
            ));
        }
    }
    for (index, pair) in catalog.difficulty_weights.windows(2).enumerate() {
        let total_variation = pair[0]
            .iter()
            .zip(pair[1])
            .map(|(left, right)| left.abs_diff(right))
            .sum::<u16>()
            / 2;
        if total_variation < CAMPAIGN_MIN_ADJACENT_WEIGHT_TV_PERCENT {
            return Err(format!(
                "difficulty tiers {index} and {} must differ by at least {} percentage points",
                index + 1,
                CAMPAIGN_MIN_ADJACENT_WEIGHT_TV_PERCENT
            ));
        }
    }
    if catalog.maps.len() != 10 {
        return Err("Campaign v3 must contain exactly ten maps".into());
    }
    for (map_index, map) in catalog.maps.iter().enumerate() {
        let expected_map = u8::try_from(map_index + 1).map_err(|error| error.to_string())?;
        if map.map_id != expected_map {
            return Err(format!("map IDs must be ordered; expected {expected_map}"));
        }
        if map.levels.len() != 10 {
            return Err(format!(
                "map {} must contain exactly ten levels",
                map.map_id
            ));
        }
        for (level_index, level) in map.levels.iter().enumerate() {
            let level_number = u8::try_from(level_index + 1).map_err(|error| error.to_string())?;
            let rules = campaign_rules(map, level_number, *level, &catalog.difficulty_weights)?;
            if !rules.is_valid() {
                return Err(format!(
                    "map {} level {} has invalid rules",
                    map.map_id,
                    level_index + 1
                ));
            }
            let stars = rules.stars.expect("Campaign rules carry star sources");
            if !stars.primary.is_present() || !stars.secondary.is_present() {
                return Err(format!(
                    "map {} level {} must author both primary and secondary constraints",
                    map.map_id,
                    level_index + 1
                ));
            }
            if level_index > 0 && level.0 < map.levels[level_index - 1].0 {
                return Err(format!(
                    "map {} level {} must preserve difficulty",
                    map.map_id,
                    level_index + 1
                ));
            }
        }
    }
    match realms::failures(catalog).into_iter().next() {
        Some(failure) => Err(failure),
        None => Ok(()),
    }
}

fn earn_rules_are_this_cores(catalog: &CampaignCatalog) -> bool {
    let compiled = zkube_core::REALM_RULES.iter().map(|realm| {
        [
            u16::from(realm.guardian.bonus.tag()),
            u16::from(realm.guardian.trigger),
            realm.guardian.threshold,
            u16::from(realm.starting_height),
        ]
    });
    catalog.maps.iter().map(|map| map.rules).eq(compiled)
}

fn render_realm_rules_rust(catalog: &CampaignCatalog) -> String {
    let mut output = String::from(
        "\npub const REALM_RULES: [RealmRules; CAMPAIGN_MAP_COUNT] = [\n",
    );
    for map in &catalog.maps {
        let [bonus, trigger, threshold, starting_height] = map.rules;
        let bonus = format!(
            "{:?}",
            Bonus::from_tag(u8::try_from(bonus).unwrap()).unwrap()
        );
        writeln!(output, "    RealmRules {{\n        guardian: Guardian {{\n            bonus: Bonus::{bonus},\n            trigger: {trigger},\n            threshold: {threshold},\n        }},\n        starting_height: {starting_height},\n    }},").unwrap();
    }
    output.push_str("];\n");
    output
}

fn campaign_rules(
    map: &CampaignMap,
    level_number: u8,
    level: EncodedLevel,
    weights: &[[u16; 5]],
) -> Result<RunRules, String> {
    let difficulty = usize::from(level.0);
    if difficulty >= weights.len() {
        return Err(format!(
            "map {} references difficulty {difficulty}",
            map.map_id
        ));
    }
    let bonus = u8::try_from(map.rules[0])
        .ok()
        .and_then(Bonus::from_tag)
        .ok_or_else(|| format!("map {} has unknown bonus {}", map.map_id, map.rules[0]))?;
    RunRules::campaign(
        zkube_core::RealmRules {
            guardian: Guardian {
                bonus,
                trigger: u8::try_from(map.rules[1])
                    .map_err(|_| format!("map {} trigger exceeds u8", map.map_id))?,
                threshold: map.rules[2],
            },
            starting_height: u8::try_from(map.rules[3])
                .map_err(|_| format!("map {} starting rows exceed u8", map.map_id))?,
        },
        level_number,
        level.0,
        constraint(level.1)?,
        constraint(level.2)?,
    )
    .ok_or_else(|| {
        format!(
            "map {} level {level_number} has invalid Campaign rules",
            map.map_id
        )
    })
}

fn constraint(tuple: [u8; 3]) -> Result<Constraint, String> {
    let kind = ConstraintKind::from_tag(tuple[0])
        .ok_or_else(|| format!("unknown Campaign constraint {}", tuple[0]))?;
    Ok(Constraint {
        kind,
        value: tuple[1],
        required_count: tuple[2],
    })
}

fn render_tier_weights_rust(catalog: &CampaignCatalog) -> String {
    let mut rendered = String::from(
        "\
         pub const TIER_BLOCK_WEIGHTS: [[u16; 5]; 8] = [\n",
    );
    for weights in &catalog.difficulty_weights {
        writeln!(rendered, "    {weights:?},").expect("writing to a String cannot fail");
    }
    rendered.push_str("];\n");
    rendered
}

fn render_protocol_constants(catalog: &CampaignCatalog) -> String {
    let catalog_version = zkube_core::CATALOG_VERSION;
    let board_capacity = zkube_program::state::ARENA_BOARD_CAPACITY;
    let entry_size = <zkube_program::state::ArenaBoardEntry as anchor_lang::Space>::INIT_SPACE;
    let max_board_rent = zkube_program::state::maximum_board_rent_lamports();
    let cadence_two_days = 2
        * (max_board_rent
            + anchor_lang::prelude::Rent::default().minimum_balance(
                8 + <zkube_program::state::ArenaDaily as anchor_lang::Space>::INIT_SPACE,
            ));
    let close_offset = zkube_core::DAILY_RUN_CLOSE_OFFSET;
    let recovery_seconds = zkube_core::RUN_RECOVERY_SECONDS;
    let tier_block_weights = &catalog.difficulty_weights;
    let rent_rate = zkube_program::state::CLUSTER_RENT_LAMPORTS_PER_BYTE;
    let first_entry = zkube_program::state::FirstEntryAccounts::sizes();
    let (player_space, run_space, buffer_space, record_space, metadata_space) = (
        first_entry.arena_player,
        first_entry.active_run,
        first_entry.delegation_buffer,
        first_entry.delegation_record,
        first_entry.delegation_metadata,
    );
    let player_rent = first_entry.arena_player_rent();
    let run_rent = first_entry.active_run_rent();
    let delegation_funding = first_entry.delegation_funding();
    let session_fee = zkube_program::state::DELEGATION_SESSION_FEE_LAMPORTS;
    format!(
        "\
         export const PROTOCOL_ACCOUNT_VERSION = {PROTOCOL_ACCOUNT_VERSION} as const;\n\
         export const PLAYER_STATE_ACCOUNT_VERSION = {PLAYER_STATE_ACCOUNT_VERSION} as const;\n\
         export const ARENA_BOARD_CAPACITY = {board_capacity} as const;\n\
         export const ARENA_BOARD_ENTRY_SIZE = {entry_size} as const;\n\
         export const MAX_BOARD_RENT_LAMPORTS = {max_board_rent} as const;\n\
         export const CADENCE_FUNDING_TWO_DAY_LAMPORTS = {cadence_two_days} as const;\n\
         export const DAILY_RUN_CLOSE_OFFSET = {close_offset} as const;\n\
         export const RUN_RECOVERY_SECONDS = {recovery_seconds} as const;\n\
         export const CLUSTER_RENT_LAMPORTS_PER_BYTE = {rent_rate} as const;\n\
         export const FIRST_ENTRY_ACCOUNT_SPACES = {{ arenaPlayer: {player_space}, activeRun: {run_space}, \
         delegationBuffer: {buffer_space}, delegationRecord: {record_space}, delegationMetadata: {metadata_space} }} as const;\n\
         export const ARENA_PLAYER_RENT_LAMPORTS = {player_rent} as const;\n\
         export const ACTIVE_RUN_RENT_LAMPORTS = {run_rent} as const;\n\
         export const DELEGATION_FUNDING_LAMPORTS = {delegation_funding} as const;\n\
         export const DELEGATION_SESSION_FEE_LAMPORTS = {session_fee} as const;\n\
         export const ARENA_ENTRY_LAMPORTS = {ARENA_ENTRY_LAMPORTS}n;\n\
         export const ENTRY_DAILY_LAMPORTS = {ENTRY_DAILY_LAMPORTS}n;\n\
         export const ENTRY_OPERATOR_LAMPORTS = {ENTRY_OPERATOR_LAMPORTS}n;\n\
         export const SOL_PAYOUT_UNIT_LAMPORTS = {SOL_PAYOUT_UNIT_LAMPORTS}n;\n\
         export const SECONDS_PER_DAY = {SECONDS_PER_DAY} as const;\n\
         export const DAILY_REWARD_CLAIM_WINDOW_SECONDS = {DAILY_REWARD_CLAIM_WINDOW_SECONDS} as const;\n\
         export const DAILY_PAIR_COUNT = {DAILY_PAIR_COUNT} as const;\n\
         export const DAILY_MAX_MOVES = {DAILY_MAX_MOVES} as const;\n\
         export const PRESSURE_STEP = {PRESSURE_STEP} as const;\n\
         export const CATALOG_VERSION = {catalog_version} as const;\n\
         export const CAMPAIGN_TARGET_LADDER = {CAMPAIGN_TARGET_LADDER:?} as const;\n\
         export const TIER_BLOCK_WEIGHTS = {tier_block_weights:?} as const;\n"
    )
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn committed_catalog_validates_and_emits_protocol_constants() {
        let source = include_str!("../../../fixtures/campaign-catalog.json");
        let catalog: CampaignCatalog = serde_json::from_str(source).unwrap();
        validate_catalog(&catalog).unwrap();
        let versions = render_protocol_constants(&catalog);
        assert!(versions.contains(&format!(
            "PROTOCOL_ACCOUNT_VERSION = {}",
            zkube_core::PROTOCOL_ACCOUNT_VERSION
        )));
        assert!(versions.contains("PLAYER_STATE_ACCOUNT_VERSION = 4"));
        assert!(versions.contains(&format!(
            "CATALOG_VERSION = {}",
            zkube_core::CATALOG_VERSION
        )));
        assert!(versions.contains("ARENA_ENTRY_LAMPORTS = 10000000n"));
        assert!(versions.contains("ENTRY_DAILY_LAMPORTS = 9000000n"));
        assert!(versions.contains("PRESSURE_STEP = 15"));
        assert!(versions.contains("TIER_BLOCK_WEIGHTS = [[25, 30, 25, 15, 5]"));
    }

    #[test]
    fn a_catalogue_with_other_earn_rules_than_the_core_is_noticed() {
        let source = include_str!("../../../fixtures/campaign-catalog.json");
        let mut catalog: CampaignCatalog = serde_json::from_str(source).unwrap();
        assert!(earn_rules_are_this_cores(&catalog));
        catalog.maps[7].rules[2] += 1;
        assert!(!earn_rules_are_this_cores(&catalog));
    }

    #[test]
    fn generated_pressure_multiplier_matches_the_core_at_every_tier() {
        let source = include_str!("../../../fixtures/campaign-catalog.json");
        let catalog: CampaignCatalog = serde_json::from_str(source).unwrap();
        let outputs = native_client::outputs(&catalog).unwrap();
        let protocol = outputs
            .iter()
            .find(|(path, _)| path.ends_with("Protocol.g.cs"))
            .map(|(_, text)| text)
            .unwrap();
        let (base, step) = (
            zkube_core::PRESSURE_MULTIPLIER_BASE_PERCENT,
            zkube_core::PRESSURE_MULTIPLIER_STEP_PERCENT,
        );
        assert!(protocol.contains(&format!(
            "PressureMultiplierPercent(byte tier) => {base}U + {step}U * tier;"
        )));
        for tier in 0..=u8::MAX {
            assert_eq!(
                u32::from(zkube_core::pressure_multiplier_percent(tier)),
                u32::from(base) + u32::from(step) * u32::from(tier)
            );
        }
    }

    #[test]
    fn campaign_structure_keeps_weight_divergence() {
        let source = include_str!("../../../fixtures/campaign-catalog.json");
        let mut catalog: CampaignCatalog = serde_json::from_str(source).unwrap();
        catalog.difficulty_weights[1] = catalog.difficulty_weights[0];
        assert!(
            validate_catalog(&catalog)
                .unwrap_err()
                .contains("must differ by at least")
        );
    }

    #[test]
    fn campaign_catalog_rejects_an_authored_budget() {
        assert!(serde_json::from_str::<EncodedLevel>("[0,[3,0,6],[9,2,1]]").is_ok());
        assert!(serde_json::from_str::<EncodedLevel>("[10,16,0,[3,0,6],[9,2,1]]").is_err());
    }

    #[test]
    fn codegen_requires_both_constraints_on_every_level() {
        let source = include_str!("../../../fixtures/campaign-catalog.json");
        let mut catalog: CampaignCatalog = serde_json::from_str(source).unwrap();
        catalog.maps[0].levels[0].1 = [0, 0, 0];
        catalog.maps[0].levels[0].2 = [0, 0, 0];
        assert!(
            validate_catalog(&catalog)
                .unwrap_err()
                .contains("must author both primary and secondary constraints")
        );

        let mut catalog: CampaignCatalog = serde_json::from_str(source).unwrap();
        catalog.maps[0].levels[0].2 = [0, 0, 0];
        assert!(
            validate_catalog(&catalog)
                .unwrap_err()
                .contains("must author both primary and secondary constraints")
        );
    }

    #[test]
    fn codegen_enforces_constraint_class_per_slot() {
        let source = include_str!("../../../fixtures/campaign-catalog.json");
        let mut catalog: CampaignCatalog = serde_json::from_str(source).unwrap();
        catalog.maps[0].levels[2].1 = [9, 2, 1];
        assert!(validate_catalog(&catalog).is_err());
        let mut catalog: CampaignCatalog = serde_json::from_str(source).unwrap();
        catalog.maps[0].levels[7].2 = [1, 2, 1];
        assert!(validate_catalog(&catalog).is_err());
    }
}
