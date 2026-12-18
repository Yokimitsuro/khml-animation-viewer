#!/usr/bin/env python3
"""Local static server for the animation viewer with correct MIME types
(ES modules need text/javascript). Usage: python serve.py [port]"""
import http.server, socketserver, sys

PORT = int(sys.argv[1]) if len(sys.argv) > 1 else 41783

class Handler(http.server.SimpleHTTPRequestHandler):
    extensions_map = {
        **http.server.SimpleHTTPRequestHandler.extensions_map,
        '.js': 'text/javascript', '.mjs': 'text/javascript', '.css': 'text/css',
        '.glb': 'model/gltf-binary', '.gltf': 'model/gltf+json',
        '.json': 'application/json', '.wasm': 'application/wasm',
    }
    def end_headers(self):
        self.send_header('Cache-Control', 'no-store, max-age=0')
        super().end_headers()

socketserver.TCPServer.allow_reuse_address = True
with socketserver.TCPServer(('127.0.0.1', PORT), Handler) as httpd:
    print(f'Animation viewer: http://127.0.0.1:{PORT}/anim_viewer.html')
    httpd.serve_forever()
