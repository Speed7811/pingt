import sys
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path
from urllib.parse import parse_qs, urlparse

served_folder = Path(sys.argv[1])
port_file = Path(sys.argv[2])


class DownloadHandler(BaseHTTPRequestHandler):
    def do_GET(self):
        url = urlparse(self.path)
        query = parse_qs(url.query)
        channel = query.get("channel", ["release"])[0]
        file_names = {"/go/pingt-install-linux": "install.sh", "/go/pingt-download": query.get("file", [""])[0]}
        file = served_folder / channel / Path(file_names.get(url.path, "")).name

        if not file.is_file():
            self.send_error(404)
            return

        self.send_response(200)
        self.end_headers()
        self.wfile.write(file.read_bytes())

    def log_message(self, *arguments):
        pass


server = HTTPServer(("127.0.0.1", 0), DownloadHandler)
port_file.write_text(str(server.server_port))
server.serve_forever()
