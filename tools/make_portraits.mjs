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
// The named cast (and the player) also get a story bust in Portraits/Busts/: the
// same face with no backdrop, standing on a drawn torso (a shirt in their style
// colour, the mentor's kurta, the rival's academy polo), for dialogue cards,
// and a greyed "_dim" twin of each for when they are listening.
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
  tea_stall_sekar: { hair: 25, skin: 'brown', hairColor: 'salt', beard: 1, mouth: 'happy01' },
  auto_kumar: { hair: 5, skin: 'dark', beard: 2, mouth: 'happy05' },
  selvi_akka: { hair: 45, skin: 'medium', flowers: true, earrings: 1, mouth: 'happy05' },
  ice_kuppan: { hair: 39, skin: 'deep', beard: 1, glasses: 2, mouth: 'happy13' },
  jameel_bhai: { hair: 28, skin: 'warm', hairColor: 'white', beard: 2, mouth: 'happy01' },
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
  kavya: { hair: 24, skin: 'warm', flowers: true },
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

// ---- story busts ------------------------------------------------------------------

const BUSTS = ['player', 'mentor', 'rival', 'ice_kuppan', 'jameel_bhai', 'kumaran', 'stanley', 'revathi',
  'meena', 'karthik', 'vikram', 'anjali', 'tea_stall_sekar', 'auto_kumar', 'selvi_akka'];
const SHIRT = {
  aggressive: ['e8553a', 'a82a18'],
  defensive: ['3f86d8', '1d4f9c'],
  trickster: ['9466e0', '5a33a8'],
  steady: ['3fae62', '1f7038'],
  mentor: ['f6eedb', 'cdbf9e'],
  player: ['ffae3a', 'd9661a'],
  rival: ['ffffff', 'c9d3e0'],
};

// The torso sits behind the face; the face's neck overlaps the shirt's neckline.
function torso(id, style) {
  const [hi, lo] = SHIRT[id === 'mentor' ? 'mentor' : id === 'player' ? 'player' : id === 'rival' ? 'rival' : style] || SHIRT.steady;
  const ink = '1a1410';
  const body = 'M 26 800 L 44 660 C 56 574 132 530 228 500 Q 320 478 412 500 C 508 530 584 574 596 660 L 614 800 Z';
  let extra = '';
  if (id === 'mentor') {
    // a kurta: a placket with three buttons and a band collar
    extra = `<path d="M 320 520 L 320 760" stroke="#${lo}" stroke-width="10" stroke-linecap="round"/>` +
      [580, 640, 700].map((y) => `<circle cx="334" cy="${y}" r="9" fill="#c9a24a" stroke="#${ink}" stroke-width="3"/>`).join('') +
      `<path d="M 236 505 Q 320 545 404 505" stroke="#${lo}" stroke-width="20" fill="none" stroke-linecap="round"/>`;
  } else if (id === 'rival') {
    // the academy polo: a navy collar and a crest
    extra = `<path d="M 232 500 L 300 560 L 320 520 L 340 560 L 408 500" fill="#1d3a6e" stroke="#${ink}" stroke-width="5" stroke-linejoin="round"/>` +
      `<path d="M 448 600 l 40 0 l 0 34 q -20 18 -40 0 z" fill="#1d3a6e" stroke="#${ink}" stroke-width="3"/>` +
      `<path d="M 320 540 L 320 640" stroke="#${lo}" stroke-width="6"/>`;
  } else {
    extra = `<path d="M 236 502 Q 320 548 404 502" stroke="#${lo}" stroke-width="18" fill="none" stroke-linecap="round"/>`;
  }
  return `<defs><linearGradient id="shirt" x1="0" y1="0" x2="0.4" y2="1"><stop offset="0" stop-color="#${hi}"/><stop offset="1" stop-color="#${lo}"/></linearGradient></defs>` +
    `<path d="${body}" fill="url(#shirt)" stroke="#${ink}" stroke-width="7" stroke-linejoin="round"/>` +
    extra;
}

function renderBust(id, seed, style) {
  const look = LOOKS[id];
  const o = options(seed, look, style);
  delete o.backgroundType;
  delete o.backgroundRotation;
  delete o.backgroundColor;
  o.radius = 0;
  o.scale = 100;
  o.translateY = 0;
  o.size = 520;
  const head = createAvatar(lorelei, o).toString().replace(/<\?xml[^>]*>/, '');
  const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="640" height="800" viewBox="0 0 640 800">` +
    torso(id, style) + `<g transform="translate(66 22)">${head}</g></svg>`;
  const png = new Resvg(svg, { fitTo: { mode: 'width', value: 640 } }).render().asPng();
  fs.mkdirSync(path.join(out, 'Busts'), { recursive: true });
  fs.writeFileSync(path.join(out, 'Busts', `${id}.png`), png);
  // The listening twin: greyed and dimmed, for whoever is not speaking in a scene.
  const listen = '<defs><filter id="listen" color-interpolation-filters="sRGB">' +
    '<feColorMatrix type="saturate" values="0.18"/>' +
    '<feComponentTransfer><feFuncR type="linear" slope="0.52"/><feFuncG type="linear" slope="0.5"/><feFuncB type="linear" slope="0.5"/></feComponentTransfer>' +
    '</filter></defs>';
  const dim = `<svg xmlns="http://www.w3.org/2000/svg" width="640" height="800" viewBox="0 0 640 800">${listen}<g filter="url(#listen)">` +
    torso(id, style) + `<g transform="translate(66 22)">${head}</g></g></svg>`;
  fs.writeFileSync(path.join(out, 'Busts', `${id}_dim.png`), new Resvg(dim, { fitTo: { mode: 'width', value: 640 } }).render().asPng());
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
const styles = Object.fromEntries(cast.map((c) => [c.id, c]));
for (const id of BUSTS) {
  const c = styles[id];
  if (id !== 'player' && !c) continue;
  renderBust(id, c ? c.portrait_seed : 'player', id === 'player' ? 'player' : c.id === 'mentor' ? 'mentor' : c.style);
}
// ---- player avatars --------------------------------------------------------------
// avatar_01..avatar_24, picked on the profile. The server accepts exactly these ids
// (carrom/profile.rs), so the count is contract: change both together.
const AVATAR_BACKS = [['ffcf6a', 'ef7d1a'], ['64b5f6', '1e5fb4'], ['8fd982', '2f8f45'], ['ba8cff', '6a3fc8'], ['ff8a65', 'd84315'], ['4dd0e1', '00838f']];
const AVATAR_HAIR = [4, 22, 27, 5, 45, 24, 39, 10, 30, 13, 17, 35];
const skins = Object.keys(SKIN);
fs.mkdirSync(path.join(out, 'Avatars'), { recursive: true });
for (let i = 1; i <= 24; i++) {
  const id = 'avatar_' + String(i).padStart(2, '0');
  const look = {
    hair: AVATAR_HAIR[(i - 1) % AVATAR_HAIR.length],
    skin: skins[(i * 3) % skins.length],
    hairColor: i % 7 === 0 ? 'soft' : 'black',
    beard: i % 5 === 0 && i !== 5 ? 1 : 0,
    glasses: i % 6 === 0 ? 5 : 0,
    flowers: i === 5 || i === 17,
    earrings: [5, 11, 17, 23].includes(i) ? 1 : 0,
    mouth: MOUTHS[i % MOUTHS.length],
  };
  const o = options('player-' + id, look, 'steady');
  o.backgroundColor = AVATAR_BACKS[(i - 1) % AVATAR_BACKS.length];
  const svg = createAvatar(lorelei, o).toString();
  fs.writeFileSync(path.join(out, 'Avatars', `${id}.png`), new Resvg(svg, { fitTo: { mode: 'width', value: 256 } }).render().asPng());
}

for (const f of fs.readdirSync(out)) {
  if (f.endsWith('.png') && !written.has(f.slice(0, -4))) fs.unlinkSync(path.join(out, f));
}
console.log(`${written.size} portraits and ${BUSTS.length} busts -> ${path.relative(root, out)}`);
