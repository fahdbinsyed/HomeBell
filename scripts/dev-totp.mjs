// Prints the current TOTP code for a base32 secret (development only).
// Default: the demo owner's well-known secret from backend DevSeeder (owner@homebell.test).
// Usage: node scripts/dev-totp.mjs [BASE32SECRET]
import { createHmac } from 'node:crypto';

const secret = (process.argv[2] ?? 'JBSWY3DPEHPK3PXP').replace(/=+$/, '').toUpperCase();
const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
let bits = '';
for (const ch of secret) bits += alphabet.indexOf(ch).toString(2).padStart(5, '0');
const key = Buffer.from(bits.match(/.{8}/g).map((b) => parseInt(b, 2)));

const counter = Buffer.alloc(8);
counter.writeBigUInt64BE(BigInt(Math.floor(Date.now() / 30_000)));
const h = createHmac('sha1', key).update(counter).digest();
const o = h[h.length - 1] & 0xf;
const code = ((h.readUInt32BE(o) & 0x7fffffff) % 1_000_000).toString().padStart(6, '0');
console.log(code);
