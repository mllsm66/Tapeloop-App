#!/usr/bin/env python3
"""UI preview without Windows: serves build/web with demo data. Usage: tools/mock_server.py [--unpaired]"""
import json, subprocess, sys, tempfile
from http.server import HTTPServer, SimpleHTTPRequestHandler
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent / "build" / "web"
UNPAIRED = "--unpaired" in sys.argv
ART = Path(tempfile.gettempdir()) / "tapeloop-demo-art.png"
if not ART.exists():  # abstract demo cover, no real album art
    subprocess.run(["convert", "-size", "600x600", "gradient:#F97316-#7C3AED", "-swirl", "120", str(ART)], check=True)

STATE = {"hasMedia": True, "app": "Apple Music", "title": "Midnight Drive", "artist": "Nova Lines",
         "album": "Night Shift", "playing": True, "canPrev": True, "canNext": True, "canToggle": True,
         "canSeek": True, "dur": 214, "pos": 83, "art": "demo", "vol": 0.62, "appVol": 0.8, "pc": "WOHNZIMMER-PC"}
PAIR = {"code": "482913", "url": "http://192.168.1.20:47811/", "lan": True, "seconds": 287, "devices": 1}


class Handler(SimpleHTTPRequestHandler):
    def __init__(self, *a, **kw):
        super().__init__(*a, directory=str(ROOT), **kw)

    def send_json(self, obj, status=200):
        body = json.dumps(obj).encode()
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        path = self.path.split("?")[0]
        if path == "/api/state":
            return self.send_json({}, 401) if UNPAIRED else self.send_json(STATE)
        if path == "/api/pairinfo":
            return self.send_json(PAIR)
        if path == "/api/art":
            data = ART.read_bytes()
            self.send_response(200)
            self.send_header("Content-Type", "image/png")
            self.send_header("Content-Length", str(len(data)))
            self.end_headers()
            return self.wfile.write(data)
        return super().do_GET()

    def do_POST(self):
        self.send_response(204)
        self.end_headers()


SimpleHTTPRequestHandler.extensions_map[".webmanifest"] = "application/manifest+json"
HTTPServer(("127.0.0.1", 47812 if UNPAIRED else 47811), Handler).serve_forever()
