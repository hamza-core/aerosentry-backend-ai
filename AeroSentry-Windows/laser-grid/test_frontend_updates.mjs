// Laser grid end-to-end test: a fake ESP32 sends UDP beam messages, and a real browser checks that the
// web app's Laser grid page updates live (and how fast).
//
// Needs: the backend running (it listens on UDP 4210) and the web app (npx vite) running.
//   node test_frontend_updates.mjs
//   node test_frontend_updates.mjs --api http://localhost:5078 --web http://localhost:5173 --udp 127.0.0.1
//
// It signs in as (or creates) the admin laser-demo@aerosentry.test, with a property "Laser Demo" and a
// 4 x 4 laser grid "Demo grid" (Device ID grid-1, drone starts BOTTOM-LEFT).
// Leave it running at the end (--hold) to keep the fake ESP32 alive for a phone or the iOS app.

import { createRequire } from 'module'
import dgram from 'dgram'

const args = Object.fromEntries(process.argv.slice(2).reduce((acc, a, i, all) =>
  (a.startsWith('--') ? [...acc, [a.slice(2), all[i + 1]?.startsWith('--') || all[i + 1] === undefined ? true : all[i + 1]]] : acc), []))
const API = (args.api || 'http://localhost:5078') + '/api/v1'
const WEB = args.web || 'http://localhost:5173'
const UDP_HOST = args.udp || '127.0.0.1'
const DEVICE = args.device || 'grid-1'
const EMAIL = 'laser-demo@aerosentry.test', PASSWORD = 'LaserDemo123!'

const require = createRequire(new URL('../AeroSentry-Verified/04-web-app/web-app/package.json', `file://${process.env.HOME}/laser-grid/`))
const puppeteer = require('puppeteer-core')

const call = async (method, path, body, token) => {
  const r = await fetch(API + path, { method, headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: 'Bearer ' + token } : {}) }, body: body ? JSON.stringify(body) : undefined })
  const text = await r.text()
  return { status: r.status, data: text ? JSON.parse(text) : null }
}
const sleep = (ms) => new Promise((r) => setTimeout(r, ms))

// ---- 1. an admin, a property and a laser grid ----
let login = await call('POST', '/auth/login', { email: EMAIL, password: PASSWORD })
if (login.status !== 200) {
  await call('POST', '/auth/register', { fullName: 'Laser Demo', email: EMAIL, phoneNumber: '03001234567', password: PASSWORD })
  login = await call('POST', '/auth/login', { email: EMAIL, password: PASSWORD })
}
const token = login.data.token || login.data.accessToken
let property = (await call('GET', '/properties/list', null, token)).data.find((p) => p.name === 'Laser Demo')
if (!property) property = (await call('POST', '/properties/create', { name: 'Laser Demo', address: 'Demo' }, token)).data
const gridValues = { name: 'Demo grid', rows: 4, columns: 4, squareSizeMeters: 3, deviceId: DEVICE, originCorner: 'BottomLeft' }
let grid = (await call('GET', `/laser-grids/list?propertyId=${property.id}`, null, token)).data.find((g) => g.name === 'Demo grid')
grid = grid
  ? (await call('PUT', `/laser-grids/update?propertyId=${property.id}&gridId=${grid.id}`, gridValues, token)).data
  : (await call('POST', `/laser-grids/create?propertyId=${property.id}`, gridValues, token)).data
console.log(`Grid "${grid.name}" ${grid.columns}x${grid.rows}, device ${grid.deviceId}, drone starts ${grid.originCorner}\n`)

// ---- 2. the fake ESP32: heartbeat every 200 ms, like the real board ----
const udp = dgram.createSocket('udp4')
await new Promise((r) => udp.bind(r))
udp.setBroadcast(true)
let beams = { x: '1111', y: '1111' }
let sending = true
const send = () => udp.send(`AEROLASER,${DEVICE},${beams.x},${beams.y}`, 4210, UDP_HOST)
const heartbeat = setInterval(() => { if (sending) send() }, 200)

// ---- 3. the browser, signed in, on the Laser grid page ----
const browser = await puppeteer.launch({ executablePath: '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome', headless: args.show ? false : 'new' })
const page = await browser.newPage()
await page.setViewport({ width: 1400, height: 900 })
await page.goto(WEB + '/login')
await page.waitForSelector('input')
const inputs = await page.$$('input')
await inputs[0].type(EMAIL)
await inputs[1].type(PASSWORD)
await page.keyboard.press('Enter')
await sleep(2000)
await page.goto(WEB + '/laser')
await page.waitForSelector('.laser-position', { timeout: 10000 })
// pick the demo grid if the property has several
await page.evaluate(() => { const b = [...document.querySelectorAll('.segmented button')].find((x) => x.textContent === 'Demo grid'); if (b) b.click() })
await page.waitForFunction(() => document.querySelector('.card .badge')?.textContent.includes('Lasers online'), { timeout: 5000 })

// ---- 4. the steps: what the ESP32 sends -> what the page must show ----
// Drone starts BOTTOM-LEFT on a 4x4 grid: hardware X beam n -> x = n-1; hardware Y beam n -> y = 4-n.
const steps = [
  { name: 'all beams fine', x: '1111', y: '1111', position: 'Clear', red: 0 },
  { name: 'X2 cut only', x: '1011', y: '1111', position: 'column x1 (no row yet)', red: 1 },
  { name: 'X2 + Y3 cut', x: '1011', y: '1101', position: 'cell (1,1)', red: 2, dot: true },
  { name: 'person moves: X4 + Y1', x: '1110', y: '0111', position: 'cell (3,3)', red: 2, dot: true },
  { name: 'X1 + Y4 (drone home cell)', x: '0111', y: '1110', position: 'cell (0,0)', red: 2, dot: true },
  { name: 'all clear again', x: '1111', y: '1111', position: 'Clear', red: 0 },
]

let passed = 0, failed = 0
const check = (ok, text) => { console.log(`${ok ? 'PASS' : 'FAIL'}  ${text}`); ok ? passed++ : failed++ }

for (const step of steps) {
  beams = { x: step.x, y: step.y }
  const start = Date.now()
  send()
  try {
    await page.waitForFunction((want) => document.querySelector('.laser-position')?.textContent === want, { timeout: 3000 }, step.position)
    const ms = Date.now() - start
    const red = await page.$$eval('.laser-beam.cut', (e) => e.length)
    const dot = (await page.$$('.laser-person')).length > 0
    check(red === step.red && dot === !!step.dot,
      `${step.name.padEnd(26)} -> "${step.position}" shown in ${ms} ms (red beams ${red}, dot ${dot ? 'yes' : 'no'})`)
  } catch {
    const shown = await page.$eval('.laser-position', (e) => e.textContent).catch(() => '?')
    check(false, `${step.name.padEnd(26)} -> expected "${step.position}", page shows "${shown}"`)
  }
  await sleep(600)
}

// the log lists the cuts with a position
const logRows = await page.$$eval('.table tbody tr', (rows) => rows.map((r) => r.children[1]?.textContent))
check(['(1,1)', '(3,3)', '(0,0)'].every((p) => logRows.includes(p)), `recent cuts list shows (1,1), (3,3), (0,0)`)

// the ESP32 goes silent -> offline; comes back -> online
sending = false
let start = Date.now()
try {
  await page.waitForFunction(() => document.querySelector('.card .badge')?.textContent.includes('Lasers offline'), { timeout: 6000 })
  check(true, `ESP32 unplugged  -> "Lasers offline" after ${((Date.now() - start) / 1000).toFixed(1)} s`)
} catch { check(false, 'ESP32 unplugged  -> page never showed "Lasers offline"') }
sending = true
start = Date.now()
try {
  await page.waitForFunction(() => document.querySelector('.card .badge')?.textContent.includes('Lasers online'), { timeout: 4000 })
  check(true, `ESP32 back       -> "Lasers online" after ${((Date.now() - start) / 1000).toFixed(1)} s`)
} catch { check(false, 'ESP32 back       -> page never showed "Lasers online"') }

await page.screenshot({ path: 'laser-test-result.png' })
console.log(`\n${passed} passed, ${failed} failed. Screenshot: laser-test-result.png`)
await browser.close()

if (args.hold) {
  // keep the fake ESP32 running (e.g. to watch the iOS app): person at (1,1) until Ctrl+C
  beams = { x: '1011', y: '1101' }
  console.log('Holding: fake ESP32 keeps sending X2 + Y3 = (1,1). Ctrl+C to stop.')
} else {
  clearInterval(heartbeat)
  udp.close()
  process.exit(failed ? 1 : 0)
}
