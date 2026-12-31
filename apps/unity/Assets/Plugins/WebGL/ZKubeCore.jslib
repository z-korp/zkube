mergeInto(LibraryManager.library, {
  zkube_core_abi_version: function () {
    return window.__zkubeCore.abiVersion();
  },
  zkube_core_call: function (operation, request, length, response, capacity, written) {
    var core = window.__zkubeCore;
    var size = 4 + length + capacity;
    var base = core.zkube_wasm_alloc(size);
    var input = base + 4;
    var output = input + length;
    try {
      new Uint8Array(core.memory.buffer, input, length).set(HEAPU8.subarray(request, request + length));
      var status = core.zkube_core_call(operation, input, length, output, capacity, base);
      if (status === 0) {
        var count = new Uint32Array(core.memory.buffer, base, 1)[0];
        HEAPU8.set(new Uint8Array(core.memory.buffer, output, count), response);
        HEAPU32[written >>> 2] = count;
      }
      return status;
    } finally {
      core.zkube_wasm_free(base, size);
    }
  }
});
