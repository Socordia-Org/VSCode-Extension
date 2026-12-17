import { spawn } from "node:child_process";

// Minimal JSON-RPC/LSP client over stdio for starting the real bundled server binary in tests.
export function startLanguageServer(binaryPath, options = {}) {
  const timeoutMs = options.timeoutMs ?? 30000;
  const child = spawn(binaryPath, [], {
    cwd: options.cwd,
    env: options.env,
    stdio: ["pipe", "pipe", "pipe"],
    windowsHide: true,
  });

  const pending = new Map();
  const notifications = [];
  let nextId = 1;
  let buffer = Buffer.alloc(0);
  let stderr = "";
  let spawnError;
  let exited = false;
  let exitInfo;

  const exitedPromise = new Promise(resolve => {
    child.once("exit", (code, signal) => {
      exited = true;
      exitInfo = { code, signal };
      rejectAll(new Error(`Language server exited before answering (code=${code}, signal=${signal}). stderr: ${stderr}`));
      resolve(exitInfo);
    });
  });

  child.once("error", error => {
    spawnError = error;
    rejectAll(error);
  });

  child.stderr.on("data", chunk => {
    stderr += chunk.toString();
  });

  child.stdout.on("data", chunk => {
    buffer = Buffer.concat([buffer, chunk]);
    for (;;) {
      const headerEnd = buffer.indexOf("\r\n\r\n");
      if (headerEnd < 0) {
        break;
      }
      const headers = buffer.subarray(0, headerEnd).toString("ascii");
      const match = /content-length:\s*(\d+)/i.exec(headers);
      if (!match) {
        break;
      }
      const length = Number(match[1]);
      const messageEnd = headerEnd + 4 + length;
      if (buffer.length < messageEnd) {
        break;
      }
      const body = buffer.subarray(headerEnd + 4, messageEnd).toString("utf8");
      buffer = buffer.subarray(messageEnd);
      handleMessage(JSON.parse(body));
    }
  });

  child.stdin.on("error", error => {
    rejectAll(error);
  });

  function rejectAll(error) {
    for (const { reject, timer } of pending.values()) {
      clearTimeout(timer);
      reject(error);
    }
    pending.clear();
  }

  function send(message) {
    if (exited) {
      throw new Error(`Language server process has already exited. stderr: ${stderr}`);
    }
    const text = JSON.stringify(message);
    child.stdin.write(`Content-Length: ${Buffer.byteLength(text, "utf8")}\r\n\r\n${text}`);
  }

  function handleMessage(message) {
    if (message.id !== undefined && !message.method &&
        (Object.prototype.hasOwnProperty.call(message, "result") || Object.prototype.hasOwnProperty.call(message, "error"))) {
      const waiter = pending.get(message.id);
      if (!waiter) {
        return;
      }
      pending.delete(message.id);
      clearTimeout(waiter.timer);
      if (message.error) {
        waiter.reject(new Error(`LSP request failed: ${JSON.stringify(message.error)}`));
      } else {
        waiter.resolve(message.result);
      }
      return;
    }

    if (message.method && message.id !== undefined) {
      // Server-to-client request, for example dynamic capability registration.
      let result = null;
      if (message.method === "workspace/configuration") {
        result = (message.params?.items ?? []).map(() => null);
      }
      send({ jsonrpc: "2.0", id: message.id, result });
      return;
    }

    if (message.method) {
      notifications.push(message);
    }
  }

  function request(method, params) {
    if (spawnError) {
      return Promise.reject(spawnError);
    }
    const id = nextId++;
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => {
        pending.delete(id);
        reject(new Error(`Timeout waiting for ${method} response. stderr: ${stderr}`));
      }, timeoutMs);
      pending.set(id, { resolve, reject, timer });
      try {
        send({ jsonrpc: "2.0", id, method, params });
      } catch (error) {
        pending.delete(id);
        clearTimeout(timer);
        reject(error);
      }
    });
  }

  function notify(method, params) {
    send({ jsonrpc: "2.0", method, params });
  }

  async function stop() {
    if (!exited) {
      try {
        await request("shutdown", null);
        notify("exit", null);
        await Promise.race([
          exitedPromise,
          new Promise(resolve => setTimeout(() => {
            if (!exited) {
              child.kill();
            }
            resolve();
          }, 3000)),
        ]);
      } catch {
        if (!exited) {
          child.kill();
        }
        await exitedPromise.catch(() => {});
      }
    }
    return exitInfo;
  }

  function kill() {
    if (!exited) {
      child.kill();
    }
  }

  return {
    child,
    request,
    notify,
    stop,
    kill,
    notifications,
    getStderr: () => stderr,
  };
}
