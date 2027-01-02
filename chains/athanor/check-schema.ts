import { deepStrictEqual } from "node:assert";
import { readFileSync } from "node:fs";
import { hash } from "starknet";
import schema from "./schema.json";
import { zkube } from "./bridge/deployments.json";

interface Entry {
  name: string;
  type: string;
  members?: { name: string; type: string }[];
  items?: { name: string; state_mutability: string }[];
}

function artifact(name: string) {
  return JSON.parse(
    readFileSync(
      new URL(
        "./cairo/target/dev/zkube_athanor_" + name + ".contract_class.json",
        import.meta.url,
      ),
      "utf8",
    ),
  );
}
deepStrictEqual(schema.games.contract, zkube.target);
for (const { name, classHash } of zkube.classes) {
  deepStrictEqual(
    hash.computeContractClassHash(artifact(name)),
    classHash,
    name,
  );
}
const { abi }: { abi: Entry[] } = artifact(zkube.target);
for (const model of schema.models) {
  const name = "zkube_athanor::contract::" + model.name;
  const layout = abi.find((entry) => entry.name === name);
  deepStrictEqual(
    layout?.members,
    model.members.map(({ name, type }) => ({
      name,
      type: name === "state" ? "zkube_athanor::contract::State" : type,
    })),
  );
}

const writes = abi
  .filter((entry) => entry.type === "interface")
  .flatMap((entry) => entry.items ?? [])
  .filter((item) => item.state_mutability === "external")
  .map((item) => item.name);
deepStrictEqual(
  writes.sort(),
  [...zkube.entrypoints.vrf, ...zkube.entrypoints.open].sort(),
);
