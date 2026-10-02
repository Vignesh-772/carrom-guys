#!/usr/bin/env node
// Renders a round 512 px portrait for every character in characters.json,
// plus the default player avatar, into Resources/Carrom/UI/Portraits/.
//
// Style: DiceBear "Lorelei" by Lisa Wischofsky, CC0 1.0 (confirmed on
// https://www.dicebear.com/licenses/). The seed is the character's
// portrait_seed, never anything personal. LOOKS pins the parts a seed would
// otherwise pick at random, so the cast reads as a South Indian and Indian
// neighbourhood: skin tones, hair (jasmine for Selvi Akka, grey for the
// veterans), beards and glasses chosen per character. The backdrop colour
// says how they play: red aggressive, blue defensive, purple trickster,
// green steady, gold for the mentor.
//
// The generator packages are build-time only and are not shipped:
//   npm install --prefix <dir> @dicebear/core @dicebear/lorelei @resvg/resvg-js
//   node tools/make_portraits.mjs --modules <dir>
import fs from 'node:fs';
import path from 'node:path';
import { createRequire } from 'node:module';
import { fileURLToPath, pathToFileURL } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const data = path.join(root, 'unity/Assets/Carrom/Resources/Carrom/Data/characters.json');
const out = path.join(root, 'unity/Assets/Carrom/Resources/Carrom/UI/Portraits');

const args = process.argv.slice(2);
const modules = args.includes('--modules') ? path.resolve(args[args.indexOf('--modules') + 1]) : root;
const req = createRequire(path.join(modules, 'package.json'));
const load = async (name) => import(pathToFileURL(req.resolve(name)).href);
const { createAvatar } = await load('@dicebear/core');
const lorelei = await load('@dicebear/lorelei');
const { Resvg } = await load('@resvg/resvg-js');

const SKIN = { deep: '7a4520', dark: '8d5524', brown: '9a5b2e', medium: 'a86a3c', warm: 'b97a4a', tan: 'c68642', light: 'd19a6a' };
const HAIR = { black: '161616', soft: '2a1d15', salt: '6b6b6b', grey: 'a9a9a9', white: 'd8d8d8' };
const BACK = {
  aggressive: ['ff8a65', 'd84315'],
  defensive: ['64b5f6', '1e5fb4'],
  trickster: ['ba8cff', '6a3fc8'],
  steady: ['8fd982', '2f8f45'],
  mentor: ['ffd77a', 'e09a1c'],
  player: ['ffcf6a', 'ef7d1a'],
};

// hair: Lorelei variant number. beard 1 = full, 2 = pointed. glasses 2 = shades.
const LOOKS = {
  player: { hair: 4, skin: 'medium', mouth: 'happy02', back: 'player' },
  mentor: { hair: 28, skin: 'warm', hairColor: 'grey', beard: 1, glasses: 5, mouth: 'happy05', back: 'mentor' },
  rival: { hair: 22, skin: 'tan', mouth: 'happy13' },
  tea_shop_mani: { hair: 25, skin: 'brown', hairColor: 'salt', beard: 1, mouth: 'happy01' },
  auto_kumar: { hair: 5, skin: 'dark', beard: 2, mouth: 'happy05' },
  selvi_akka: { hair: 45, skin: 'medium', flowers: true, earrings: 1, mouth: 'happy05' },
  harbour_raja: { hair: 39, skin: 'deep', beard: 1, glasses: 2, mouth: 'happy13' },
  babu_bhai: { hair: 28, skin: 'warm', hairColor: 'white', beard: 2, mouth: 'happy01' },
  kumaran: { hair: 27, skin: 'medium', mouth: 'happy02' },
  revathi: { hair: 33, skin: 'warm', earrings: 2, mouth: 'happy01' },
  stanley: { hair: 3, skin: 'dark', glasses: 4, mouth: 'happy01' },
  karthik: { hair: 8, skin: 'brown', beard: 2, mouth: 'happy13' },
  meena: { hair: 35, skin: 'brown', earrings: 3, flowers: true, mouth: 'happy05' },
  anjali: { hair: 40, skin: 'light', earrings: 1, mouth: 'happy13' },
  vikram: { hair: 2, skin: 'light', beard: 2, glasses: 3, mouth: 'happy01' },
  arul: { hair: 1, skin: 'brown' },
  divya: { hair: 31, skin: 'medium', earrings: 1 },
  imran: { hair: 9, skin: 'tan', beard: 2 },
  prakash: { hair: 7, skin: 'dark' },
  lakshmi: { hair: 29, skin: 'warm', flowers: true },
  gopi: { hair: 39, skin: 'deep' },
  farhan: { hair: 47, skin: 'tan', beard: 1 },
  nisha: { hair: 21, skin: 'brown', earrings: 3 },
  hari: { hair: 43, skin: 'medium' },
  priya: { hair: 13, skin: 'warm', earrings: 2 },
  mohan: { hair: 3, skin: 'dark', beard: 1 },
  shalini: { hair: 41, skin: 'medium' },
  bala: { hair: 22, skin: 'deep' },
  ayesha: { hair: 16, skin: 'tan', earrings: 1 },
  ganesh: { hair: 38, skin: 'brown', beard: 2 },
  keerthi: { hair: 24, skin: 'warm', flowers: true },
  rohan: { hair: 12, skin: 'light' },
  simran: { hair: 15, skin: 'light', earrings: 2 },
  sourav: { hair: 6, skin: 'tan', glasses: 4 },
  deepa: { hair: 19, skin: 'medium' },
  irfan: { hair: 30, skin: 'tan', beard: 1 },
  neha: { hair: 23, skin: 'light', earrings: 3 },
  agnelo: { hair: 37, skin: 'warm' },
  rajveer: { hair: 36, skin: 'tan', beard: 1 },
};

// Open, friendly faces only: no winks, frowns or tongues unless a look asks for one.
const EYES = [2, 4, 6, 7, 8, 9, 10, 11, 12, 14, 16, 17, 20, 21, 23, 24];
const MOUTHS = ['happy01', 'happy02', 'happy05', 'happy13'];

const v = (n) => 'variant' + String(n).padStart(2, '0');

function options(seed, look, style) {
  const back = BACK[look.back || style || 'steady'] || BACK.steady;
  const o = {
    seed,
    size: 256,
    radius: 50,
    backgroundType: ['gradientLinear'],
    backgroundRotation: [160],
    backgroundColor: back,
    scale: 92,
    translateY: 4,
    skinColor: [SKIN[look.skin] || SKIN.medium],
    hairColor: [HAIR[look.hairColor || 'black']],
    hair: [v(look.hair)],
    eyes: EYES.map(v),
    mouth: MOUTHS,
    beardProbability: look.beard ? 100 : 0,
    glassesProbability: look.glasses ? 100 : 0,
    earringsProbability: look.earrings ? 100 : 0,
    hairAccessoriesProbability: look.flowers ? 100 : 0,
    frecklesProbability: 0,
    earringsColor: ['f2c14e'],
    hairAccessoriesColor: ['ffffff'],
  };
  if (look.beard) o.beard = [v(look.beard)];
  if (look.glasses) o.glasses = [v(look.glasses)];
  if (look.earrings) o.earrings = [v(look.earrings)];
  if (look.flowers) o.hairAccessories = ['flowers'];
  if (look.mouth) o.mouth = [look.mouth];
  return o;
}

function render(id, seed, style) {
  const look = LOOKS[id];
  if (!look) throw new Error(`no look for ${id}: add it to LOOKS`);
  const svg = createAvatar(lorelei, options(seed, look, style)).toString();
  const png = new Resvg(svg, { fitTo: { mode: 'width', value: 512 } }).render().asPng();
  fs.writeFileSync(path.join(out, `${id}.png`), png);
}

fs.mkdirSync(out, { recursive: true });
const cast = JSON.parse(fs.readFileSync(data, 'utf8')).characters;
const written = new Set();
for (const c of cast) {
  render(c.id, c.portrait_seed, c.id === 'mentor' ? 'mentor' : c.style);
  written.add(c.id);
}
render('player', 'player', 'player');
written.add('player');
for (const f of fs.readdirSync(out)) {
  if (f.endsWith('.png') && !written.has(f.slice(0, -4))) fs.unlinkSync(path.join(out, f));
}
console.log(`${written.size} portraits -> ${path.relative(root, out)}`);
