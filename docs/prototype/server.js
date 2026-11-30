const http = require('http');
const fs = require('fs');
const path = require('path');
const track = process.argv[2];
const outDir = process.argv[3];
const page = path.join(__dirname, 'index.html');
http.createServer((req, res) => {
  const u = new URL(req.url, 'http://x');
  if (u.pathname === '/track.mp3') {
    res.writeHead(200, { 'Content-Type': 'audio/mpeg' });
    fs.createReadStream(track).pipe(res);
  } else if (u.pathname === '/save' && req.method === 'POST') {
    const name = path.basename(u.searchParams.get('name') || 'loop.wav').replace(/[^\w .()-]/g, '_');
    const chunks = [];
    req.on('data', c => chunks.push(c));
    req.on('end', () => {
      fs.mkdirSync(outDir, { recursive: true });
      const p = path.join(outDir, name);
      fs.writeFileSync(p, Buffer.concat(chunks));
      res.writeHead(200); res.end(p);
    });
  } else {
    res.writeHead(200, { 'Content-Type': 'text/html' });
    fs.createReadStream(page).pipe(res);
  }
}).listen(8765, '127.0.0.1', () => console.log('listening 8765'));
