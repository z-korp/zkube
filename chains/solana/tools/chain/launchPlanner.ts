import { launchDayFromEnv } from "../../shared/chain.js";
import { createHash } from "node:crypto";
import {
  Connection,
  PublicKey,
  SystemProgram,
  Transaction,
  TransactionMessage,
} from "@solana/web3.js";
import {
  CADENCE_FUNDING_SEED_LAMPORTS,
  buildAtomicArcadeLaunchPlan,
  buildSeedCadenceFundingPlan,
  buildInitializeProtocolPlan,
} from "./adminClient.js";
import { LAUNCH_DAILY_SEED_LAMPORTS } from "./adminClient.js";
import {
  assertDevnetRelease,
  accountCoder,
  OPERATOR_RESERVE_LAMPORTS,
  devnetEndpoint,
} from "./chainRelease.js";
import {
  deriveArenaDailyPda,
  deriveCadenceFundingPda,
  deriveCreditVaultPda,
  deriveProtocolConfigPda,
} from "./pdas.js";
import { dailyWindow } from "../../services/src/zkubeCore.js";
import { createReadOnlyWallet } from "./readOnlyWallet.js";
import type { TransactionPlan } from "./program.js";
import {
  SOLANA_DEVNET_GENESIS_HASH,
  ZKUBE_PROGRAM_ID,
} from "../../shared/chain.js";

const TEAM_DESTINATION_FUNDING_LAMPORTS = 1_000_000;
const REPLAY_DOMAIN_TAG = Buffer.from("zkube-replay-domain-v2\0", "utf8");

const LAUNCH_ACCOUNT_SPACES = {
  protocolConfig: accountCoder.size("protocolConfig"),
  creditVault: accountCoder.size("creditVault"),
  arenaDaily: accountCoder.size("arenaDaily"),
} as const;

export interface LaunchPlannerInput {
  cluster: "devnet";
  baseRpc: string;
  expectedGenesisHash: string;
  deployer: string;
  authority: string;
  teamDestination: string;
  replayDomainHex: string;
  launchDayId: number;
  launchCutoffUnixTimestamp: number;
  deployedProgramDataSha256: string;
  programAllocationBytes: number;
  programUpgradeAuthority: string;
  keeperReleaseFingerprint: string;
  authorityReserveLamports: number;
  deployerReserveLamports: number;
}

export interface LaunchCostPlan {
  accountRentLamports: number;
  seedLamports: number;
  transactionCount: number;
  feePerTransactionLamports: number;
  maximumFeeLamports: number;
  maximumAuthoritySpendLamports: number;
  authorityReserveLamports: number;
  requiredAuthorityBalanceLamports: number;
  authorityBalanceLamports: number;
  authorityFundingLamports: number;
  teamFundingLamports: number;
  deployerFeeLamports: number;
  maximumDeployerSpendLamports: number;
  deployerReserveLamports: number;
  requiredDeployerBalanceLamports: number;
}

export type LaunchSettings = Pick<
  LaunchPlannerInput,
  | "deployer"
  | "authority"
  | "teamDestination"
  | "replayDomainHex"
  | "launchDayId"
  | "launchCutoffUnixTimestamp"
  | "keeperReleaseFingerprint"
  | "authorityReserveLamports"
  | "deployerReserveLamports"
>;

export function launchPlannerInputFromEnv(
  env: Record<string, string | undefined> = process.env,
): LaunchPlannerInput {
  const cluster = env.ZKUBE_CLUSTER?.trim().toLowerCase();
  if (cluster !== "devnet") {
    throw new Error("ZKUBE_CLUSTER=devnet is required for launch planning");
  }
  const baseRpc = devnetEndpoint(required(env, "SOLANA_DEVNET_RPC_URL"));
  const expectedGenesisHash = SOLANA_DEVNET_GENESIS_HASH;
  return {
    cluster: "devnet",
    baseRpc,
    expectedGenesisHash,
    deployer: publicKey(required(env, "ZKUBE_DEPLOYER_PUBLIC_KEY"), "deployer"),
    authority: publicKey(
      required(env, "ZKUBE_PROTOCOL_AUTHORITY"),
      "authority",
    ),
    teamDestination: publicKey(
      required(env, "ZKUBE_TEAM_DESTINATION"),
      "team destination",
    ),
    replayDomainHex: canonicalDevnetReplayDomainHex(),
    launchDayId: launchDayFromEnv(env),
    launchCutoffUnixTimestamp: positiveInteger(
      required(env, "ZKUBE_LAUNCH_CUTOFF_UNIX"),
      "launch cutoff",
    ),
    deployedProgramDataSha256: hash(
      required(env, "ZKUBE_DEPLOYED_PROGRAM_DATA_SHA256"),
      "deployed ProgramData hash",
    ),
    programAllocationBytes: positiveInteger(
      required(env, "ZKUBE_PROGRAM_ALLOCATION_BYTES"),
      "ProgramData allocation",
    ),
    programUpgradeAuthority: publicKey(
      required(env, "ZKUBE_PROGRAM_UPGRADE_AUTHORITY"),
      "program upgrade authority",
    ),
    keeperReleaseFingerprint: hash(
      required(env, "ZKUBE_KEEPER_RELEASE_FINGERPRINT"),
      "keeper release fingerprint",
    ),
    authorityReserveLamports: env.ZKUBE_LAUNCH_AUTHORITY_RESERVE_LAMPORTS
      ? positiveInteger(
          env.ZKUBE_LAUNCH_AUTHORITY_RESERVE_LAMPORTS,
          "authority reserve",
        )
      : OPERATOR_RESERVE_LAMPORTS,
    deployerReserveLamports: env.ZKUBE_LAUNCH_DEPLOYER_RESERVE_LAMPORTS
      ? positiveInteger(
          env.ZKUBE_LAUNCH_DEPLOYER_RESERVE_LAMPORTS,
          "deployer reserve",
        )
      : OPERATOR_RESERVE_LAMPORTS,
  };
}

export async function quoteLaunchCosts(
  input: LaunchPlannerInput,
  connection: Connection,
): Promise<LaunchCostPlan> {
  await assertDevnetRelease(connection, {
    rpc: input.baseRpc,
    programDataSha256: input.deployedProgramDataSha256,
    allocationBytes: input.programAllocationBytes,
    upgradeAuthority: input.programUpgradeAuthority,
  });
  if (input.replayDomainHex !== canonicalDevnetReplayDomainHex())
    throw new Error("Launch replay domain is not canonical");
  const deployer = new PublicKey(input.deployer),
    authority = new PublicKey(input.authority);
  const teamDestination = new PublicKey(input.teamDestination);
  const slot = await connection.getSlot("confirmed");
  const observedUnixTimestamp = await connection.getBlockTime(slot);
  if (observedUnixTimestamp === null) {
    throw new Error("unable to read the current Devnet clock");
  }
  assertLaunchWindow(
    input.launchDayId,
    input.launchCutoffUnixTimestamp,
    observedUnixTimestamp,
  );
  const teamInfo = await connection.getAccountInfo(
    teamDestination,
    "confirmed",
  );
  if (
    teamInfo &&
    (teamInfo.executable ||
      !teamInfo.owner.equals(SystemProgram.programId) ||
      teamInfo.data.length !== 0)
  ) {
    throw new Error(
      "existing team destination must be System-owned and zero-data",
    );
  }
  const teamFundingLamports = teamInfo ? 0 : TEAM_DESTINATION_FUNDING_LAMPORTS;

  const targetAccounts = bootstrapTargetAccounts(input.launchDayId);
  const targetInfos = await connection.getMultipleAccountsInfo(
    targetAccounts,
    "confirmed",
  );
  const occupied = targetInfos.flatMap((info, index) =>
    info ? [targetAccounts[index]?.toBase58() ?? "unknown"] : [],
  );
  if (occupied.length > 0) {
    throw new Error(
      `full bootstrap requires fresh paused state; occupied targets: ${occupied.join(",")}`,
    );
  }

  const upgradeAuthority = new PublicKey(input.programUpgradeAuthority);
  const plans = await launchTransactionPlans(
    input,
    upgradeAuthority,
    connection,
  );

  const accountSpaces = [
    LAUNCH_ACCOUNT_SPACES.protocolConfig,
    LAUNCH_ACCOUNT_SPACES.creditVault,
  ];
  const rentFloors = await Promise.all(
    accountSpaces.map((space) =>
      connection.getMinimumBalanceForRentExemption(space, "confirmed"),
    ),
  );
  const accountRentLamports = sumSafe(rentFloors, "bootstrap account rent");
  const feePerTransactionLamports = await liveSingleSignerFee(
    connection,
    authority,
  );
  const signatures =
    plans.length + (upgradeAuthority.equals(authority) ? 0 : 1);
  const maximumFeeLamports = multiplySafe(
    feePerTransactionLamports,
    signatures,
    "bootstrap fees",
  );
  const seedLamports = sumSafe(
    [Number(LAUNCH_DAILY_SEED_LAMPORTS), CADENCE_FUNDING_SEED_LAMPORTS],
    "launch seeds",
  );
  const maximumAuthoritySpendLamports = sumSafe(
    [accountRentLamports, seedLamports, maximumFeeLamports],
    "maximum launch spend",
  );
  const requiredAuthorityBalanceLamports = sumSafe(
    [maximumAuthoritySpendLamports, input.authorityReserveLamports],
    "launch balance floor",
  );
  const authorityBalance = await connection.getBalance(authority, "confirmed");
  const authorityFundingLamports = Math.max(
    0,
    requiredAuthorityBalanceLamports - authorityBalance,
  );
  const deployerFeeLamports =
    authorityFundingLamports > 0 || teamFundingLamports > 0
      ? feePerTransactionLamports
      : 0;
  const maximumDeployerSpendLamports = sumSafe(
    [authorityFundingLamports, teamFundingLamports, deployerFeeLamports],
    "maximum deployer funding spend",
  );
  const requiredDeployerBalanceLamports = sumSafe(
    [maximumDeployerSpendLamports, input.deployerReserveLamports],
    "deployer balance floor",
  );
  const deployerBalance = await connection.getBalance(deployer, "confirmed");
  if (deployerBalance < requiredDeployerBalanceLamports) {
    throw new Error(
      `deployer balance ${deployerBalance} is below launch funding floor ${requiredDeployerBalanceLamports}`,
    );
  }
  const costs: LaunchCostPlan = {
    accountRentLamports,
    seedLamports,
    transactionCount: plans.length,
    feePerTransactionLamports,
    maximumFeeLamports,
    maximumAuthoritySpendLamports,
    authorityReserveLamports: input.authorityReserveLamports,
    requiredAuthorityBalanceLamports,
    authorityBalanceLamports: authorityBalance,
    authorityFundingLamports,
    teamFundingLamports,
    deployerFeeLamports,
    maximumDeployerSpendLamports,
    deployerReserveLamports: input.deployerReserveLamports,
    requiredDeployerBalanceLamports,
  };
  return costs;
}

function assertLaunchWindow(
  dayId: number,
  cutoffUnixTimestamp: number,
  observedUnixTimestamp: number,
): void {
  const { opensAt, runsCloseAt } = dailyWindow(dayId);
  if (
    !Number.isSafeInteger(cutoffUnixTimestamp) ||
    cutoffUnixTimestamp <= opensAt ||
    cutoffUnixTimestamp > runsCloseAt
  ) {
    throw new Error("launch cutoff must be inside that day's entry window");
  }
  if (observedUnixTimestamp > cutoffUnixTimestamp) {
    throw new Error("launch approval window has already closed");
  }
}

function bootstrapTargetAccounts(dayId: number): PublicKey[] {
  return [
    deriveProtocolConfigPda(),
    deriveCreditVaultPda(),
    deriveCadenceFundingPda(),
    deriveArenaDailyPda(dayId),
  ];
}

export function canonicalDevnetReplayDomainHex(): string {
  return createHash("sha256")
    .update(REPLAY_DOMAIN_TAG)
    .update(new PublicKey(SOLANA_DEVNET_GENESIS_HASH).toBuffer())
    .update(ZKUBE_PROGRAM_ID.toBuffer())
    .digest("hex");
}

export function buildFundingPlan(args: {
  deployer: PublicKey;
  authority: PublicKey;
  teamDestination: PublicKey;
  authorityFundingLamports: number;
  teamFundingLamports: number;
}): TransactionPlan | undefined {
  const transaction = new Transaction();
  if (args.authorityFundingLamports > 0) {
    transaction.add(
      SystemProgram.transfer({
        fromPubkey: args.deployer,
        toPubkey: args.authority,
        lamports: args.authorityFundingLamports,
      }),
    );
  }
  if (args.teamFundingLamports > 0) {
    transaction.add(
      SystemProgram.transfer({
        fromPubkey: args.deployer,
        toPubkey: args.teamDestination,
        lamports: args.teamFundingLamports,
      }),
    );
  }
  if (transaction.instructions.length === 0) return undefined;
  return {
    label: "Fund launch authority and team destination",
    transaction,
    feePayer: args.deployer,
  };
}

async function liveSingleSignerFee(
  connection: Connection,
  payer: PublicKey,
): Promise<number> {
  const latest = await connection.getLatestBlockhash("confirmed");
  const message = new TransactionMessage({
    payerKey: payer,
    recentBlockhash: latest.blockhash,
    instructions: [
      SystemProgram.transfer({
        fromPubkey: payer,
        toPubkey: payer,
        lamports: 0,
      }),
    ],
  }).compileToLegacyMessage();
  const fee = await connection.getFeeForMessage(message, "confirmed");
  if (
    fee.value === null ||
    !Number.isSafeInteger(fee.value) ||
    fee.value <= 0
  ) {
    throw new Error("unable to estimate the current Devnet launch fee");
  }
  return fee.value;
}

function required(
  env: Record<string, string | undefined>,
  key: string,
): string {
  const value = env[key]?.trim();
  if (!value) throw new Error(`${key} is required`);
  return value;
}

function publicKey(value: string, label: string): string {
  try {
    const key = new PublicKey(value);
    if (key.equals(PublicKey.default)) throw new Error("zero key");
    return key.toBase58();
  } catch {
    throw new Error(`${label} must be a nonzero Solana public key`);
  }
}

function hash(value: string, label: string): string {
  const normalized = value.trim().toLowerCase();
  if (!/^[0-9a-f]{64}$/.test(normalized)) {
    throw new Error(`${label} must be 64 lowercase hex characters`);
  }
  return normalized;
}

function positiveInteger(
  value: string,
  label: string,
  allowZero = false,
): number {
  if (!/^\d+$/.test(value)) throw new Error(`${label} must be an integer`);
  const parsed = Number(value);
  if (!Number.isSafeInteger(parsed) || (allowZero ? parsed < 0 : parsed <= 0)) {
    throw new Error(
      `${label} must be a ${allowZero ? "non-negative" : "positive"} safe integer`,
    );
  }
  return parsed;
}

function sumSafe(values: readonly number[], label: string): number {
  return values.reduce((total, value) => {
    const next = total + value;
    if (!Number.isSafeInteger(next) || next < 0) {
      throw new Error(`${label} overflow`);
    }
    return next;
  }, 0);
}

function multiplySafe(left: number, right: number, label: string): number {
  const value = left * right;
  if (!Number.isSafeInteger(value) || value < 0) {
    throw new Error(`${label} overflow`);
  }
  return value;
}

export async function launchTransactionPlans(
  input: LaunchSettings,
  upgradeAuthority: PublicKey,
  connection: Connection,
): Promise<TransactionPlan[]> {
  const wallet = createReadOnlyWallet(new PublicKey(input.authority));
  const teamDestination = new PublicKey(input.teamDestination);
  const plans: TransactionPlan[] = [];
  plans.push(
    await buildInitializeProtocolPlan({
      connection,
      authority: wallet,
      upgradeAuthority,
      config: {
        teamDestination,
        replayDomain: Uint8Array.from(
          Buffer.from(input.replayDomainHex, "hex"),
        ),
      },
    }),
  );
  plans.push(
    await buildSeedCadenceFundingPlan({
      connection,
      authority: wallet,
    }),
  );
  plans.push(
    await buildAtomicArcadeLaunchPlan({
      connection,
      authority: wallet,
      dayId: input.launchDayId,
    }),
  );

  return plans;
}
