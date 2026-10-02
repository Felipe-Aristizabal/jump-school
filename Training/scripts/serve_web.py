"""Serve the web build (Builds/Web) on http://localhost:8000 to play it in a browser. Ctrl+C stops it.

    python Training/scripts/serve_web.py [--port 8000]
"""
import argparse
import functools
import http.server

from _common import WEB


class Handler(http.server.SimpleHTTPRequestHandler):
    # Windows' registry often lacks these; a wrong type breaks WebAssembly streaming compilation.
    extensions_map = {**http.server.SimpleHTTPRequestHandler.extensions_map, ".wasm": "application/wasm", ".js": "application/javascript"}

    def end_headers(self):
        self.send_header("Cache-Control", "no-store")  # always the latest build
        super().end_headers()


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--port", type=int, default=8000)
    args = ap.parse_args()
    if not (WEB / "index.html").exists():
        raise SystemExit(f"no web build in {WEB}; run build.py --web first")
    print(f"serving {WEB} on http://localhost:{args.port}", flush=True)
    http.server.ThreadingHTTPServer(("127.0.0.1", args.port), functools.partial(Handler, directory=str(WEB))).serve_forever()


if __name__ == "__main__":
    main()
