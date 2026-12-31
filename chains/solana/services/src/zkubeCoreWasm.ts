import { readFileSync } from "node:fs";

export default readFileSync(
  new URL("../zkube-core/zkube_core_bg.wasm", import.meta.url),
) as BufferSource;
