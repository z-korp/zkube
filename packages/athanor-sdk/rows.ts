interface Frame<T> {
  sequence: number;
  snapshot: boolean;
  rows: [string, T | null][];
}

export function subscribe<T>(
  url: string,
  slug: string,
  model: string,
  gameId: number,
  update: (rows: ReadonlyMap<string, T>) => void,
) {
  const endpoint = new URL(url);
  if (endpoint.protocol === "https:") endpoint.protocol = "wss:";
  if (endpoint.protocol === "http:") endpoint.protocol = "ws:";
  endpoint.pathname = "/stream";
  endpoint.search = new URLSearchParams({
    slug,
    model,
    gameId: String(gameId),
  }).toString();
  let stopped = false;
  let socket: WebSocket;
  let retry: ReturnType<typeof setTimeout>;
  function connect() {
    const stream = new WebSocket(endpoint);
    socket = stream;
    let previous = -1;
    const rows = new Map<string, T>();
    stream.onmessage = (event) => {
      if (stopped || stream.readyState !== WebSocket.OPEN) return;
      try {
        const frame: Frame<T> = JSON.parse(event.data);
        if (
          frame.snapshot !== (previous === -1) ||
          frame.sequence !== previous + 1
        )
          throw Error("Missing frame");
        for (const [key, value] of frame.rows) {
          if (value === null) rows.delete(key);
          else rows.set(key, value);
        }
        previous = frame.sequence;
      } catch {
        stream.close();
        return;
      }
      update(new Map(rows));
    };
    stream.onclose = () => {
      if (!stopped) retry = setTimeout(connect, 1000);
    };
  }
  connect();
  return () => {
    stopped = true;
    clearTimeout(retry);
    socket.close();
  };
}
