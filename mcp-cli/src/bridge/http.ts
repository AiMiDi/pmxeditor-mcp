import http from "node:http";
import https from "node:https";

export class HttpTimeoutError extends Error {
  readonly isTimeout = true;
  constructor(message: string) {
    super(message);
    this.name = "TimeoutError";
  }
}

export interface HttpRequestOptions {
  method: "GET" | "POST";
  headers?: Record<string, string>;
  body?: string;
  timeoutMs: number;
}

export interface HttpResponseData {
  status: number;
  ok: boolean;
  text: string;
}

/**
 * Lightweight, zero-undici HTTP/HTTPS client using `node:http` with `agent: false`
 * and `Connection: close`. Avoids keep-alive handle leaks and Windows Node 24
 * libuv `UV_HANDLE_CLOSING` exit assertions triggered by undici + `AbortSignal.timeout`.
 */
export function httpRequest(urlStr: string, options: HttpRequestOptions): Promise<HttpResponseData> {
  return new Promise<HttpResponseData>((resolve, reject) => {
    let url: URL;
    try {
      url = new URL(urlStr);
    } catch (err) {
      reject(err);
      return;
    }

    const isHttps = url.protocol === "https:";
    const transport = isHttps ? https : http;
    const bodyBuf = options.body !== undefined ? Buffer.from(options.body, "utf8") : undefined;

    const headers: Record<string, string> = {
      Connection: "close",
      ...(options.headers ?? {}),
    };
    if (bodyBuf !== undefined) {
      headers["Content-Length"] = String(bodyBuf.byteLength);
    }

    let settled = false;
    let timer: ReturnType<typeof setTimeout> | null = null;

    const finish = (err: Error | null, result?: HttpResponseData) => {
      if (settled) return;
      settled = true;
      if (timer !== null) {
        clearTimeout(timer);
        timer = null;
      }
      if (err) {
        reject(err);
      } else {
        resolve(result!);
      }
    };

    const req = transport.request(
      {
        protocol: url.protocol,
        hostname: url.hostname,
        port: url.port ? Number(url.port) : isHttps ? 443 : 80,
        path: `${url.pathname}${url.search}`,
        method: options.method,
        headers,
        agent: false,
      },
      (res) => {
        const chunks: Buffer[] = [];
        res.on("data", (chunk: Buffer | string) => {
          chunks.push(typeof chunk === "string" ? Buffer.from(chunk) : chunk);
        });
        res.on("end", () => {
          const status = res.statusCode ?? 0;
          const text = Buffer.concat(chunks).toString("utf8");
          finish(null, {
            status,
            ok: status >= 200 && status < 300,
            text,
          });
        });
        res.on("error", (err) => {
          finish(err);
        });
      }
    );

    req.on("error", (err) => {
      finish(err);
    });

    if (options.timeoutMs > 0 && Number.isFinite(options.timeoutMs)) {
      timer = setTimeout(() => {
        const timeoutErr = new HttpTimeoutError(`Request timed out after ${options.timeoutMs}ms`);
        req.destroy(timeoutErr);
        finish(timeoutErr);
      }, options.timeoutMs);
      timer.unref();
    }

    if (bodyBuf !== undefined) {
      req.write(bodyBuf);
    }
    req.end();
  });
}
