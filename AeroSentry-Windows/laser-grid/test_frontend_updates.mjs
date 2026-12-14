// Laser grid end-to-end test: a fake ESP32 sends UDP beam messages (the drone cutting the beams), and a real browser checks
// that the web app follows the REAL drone's marker live. The drone has no GPS: it flies through the laser grid and every
// beam it cuts moves its cell on by one (the same beam again = back).
//
// Needs: the backend running (it listens on UDP 4210) and the web app (npx vite) running.
//   node test_frontend_updates.mjs
//   node test_frontend_updates.mjs --api http://localhost:5078 --web http://localhost:5173 --udp 127.0.0.1 --udpPort 4210
//
// It signs in as (or creates) the admin laser-demo@aerosentry.test, with a property "Laser Demo", a 3 x 3 laser grid
// "Demo grid" (Device ID demo-grid, drone starts TOP-LEFT) and a REAL drone "Real 1" that only the lasers move.

import { createRequire } from 'module'
import dgram from 'dgram'

const args = Object.fromEntries(process.argv.slice(2).reduce((acc, a, i, all) =>
  (a.startsWith('--') ? [...acc, [a.slice(2), all[i + 1]?.startsWith('--') || all[i + 1] === undefined ? true : all[i + 1]]] : acc), []))
const API = (args.api || 'http://localhost:5078') + '/api/v1'
const WEB = args.web || 'http://localhost:5173'
const UDP_HOST = args.udp || '127.0.0.1'
const UDP_PORT = Number(args.udpPort || 4210)
const DEVICE = args.device || 'demo-grid'
const EMAIL = 'laser-demo@aerosentry.test', PASSWORD = 'LaserDemo123!'

const require = createRequire(new URL('../AeroSentry-Verified/04-web-app/web-app/package.json', `file://${process.env.HOME}/laser-grid/`))
const puppeteer = require('puppeteer-core')
const call = async (method, path, body, token) => {
  const r = await fetch(API + path, { method, headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: 'Bearer ' + token } : {}) }, body: body ? JSON.stringify(body) : undefined })
  const text = await r.text()
  return { status: r.status, data: text ? JSON.parse(text) : null }
}
const sleep = (ms) => new Promise((r) => setTimeout(r, ms))

// ---- 1. an admin, a property, a 3 x 3 grid and a REAL drone ----
let login = await call('POST', '/auth/login', { email: EMAIL, password: PASSWORD })
if (login.status !== 200) {
  await call('POST', '/auth/register', { fullName: 'Laser Demo', email: EMAIL, phoneNumber: '03001234567', password: PASSWORD })
  login = await call('POST', '/auth/login', { email: EMAIL, password: PASSWORD })
}
const token = login.data.token || login.data.accessToken
let property = (await call('GET', '/properties/list', null, token)).data.find((p) => p.name === 'Laser Demo')
if (!property) property = (await call('POST', '/properties/create', { name: 'Laser Demo', address: 'Demo' }, token)).data
const gridValues = { name: 'Demo grid', rows: 3, columns: 3, squareSizeMeters: 2, deviceId: DEVICE, originCorner: 'TopLeft' }
let grid = (await call('GET', `/laser-grids/list?propertyId=${property.id}`, null, token)).data.find((g) => g.name === 'Demo grid')
grid = grid
  ? (await call('PUT', `/laser-grids/update?propertyId=${property.id}&gridId=${grid.id}`, gridValues, token)).data
  : (await call('POST', `/laser-grids/create?propertyId=${property.id}`, gridValues, token)).data
let drone = (await call('GET', `/drones/list?propertyId=${property.id}`, null, token)).data.find((d) => d.name === 'Real 1')
if (!drone) drone = (await call('POST', `/drones/create?propertyId=${property.id}`, { name: 'Real 1', laserGridId: grid.id, isSimulated: false }, token)).data
console.log(`Grid "${grid.name}" ${grid.columns}x${grid.rows}, device ${grid.deviceId}, drone starts ${grid.originCorner}; real drone "${drone.name}"\n`)

// ---- 2. the fake ESP32: heartbeat every 200 ms, like the real board ----
const udp = dgram.createSocket('udp4')
await new Promise((r) => udp.bind(r))
udp.setBroadcast(true)
let beams = { x: '111', y: '111' }
const send = () => udp.send(`AEROLASER,${DEVICE},${beams.x},${beams.y}`, UDP_PORT, UDP_HOST)
const heartbeat = setInterval(send, 200)
// the drone cuts a beam: it is cut for a moment, then the beam is clear again
const cutBeam = async (x, y) => { beams = { x, y }; send(); await sleep(500); beams = { x: '111', y: '111' }; send(); await sleep(600) }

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
await page.evaluate(() => { const b = [...document.querySelectorAll('.segmented button')].find((x) => x.textContent === 'Demo grid'); if (b) b.click() })
await page.waitForFunction(() => document.querySelector('.card .badge')?.textContent.includes('Lasers online'), { timeout: 6000 })

let passed = 0, failed = 0
const check = (ok, text) => { console.log(`${ok ? 'PASS' : 'FAIL'}  ${text}`); ok ? passed++ : failed++ }
const PAD = 44, CELL = 64
// the drone's marker is drawn in the MIDDLE of its cell (TopLeft: drawing cell = drone cell)
const markerAt = (cx, cy) => page.waitForFunction((x, y) => {
  const m = document.querySelector('.drone-mark')
  return m && m.style.transform.includes(`translate(${x}px, ${y}px)`)
}, { timeout: 3000 }, PAD + (cx + 0.5) * CELL, PAD + (cy + 0.5) * CELL).then(() => true, () => false)

// X beams: X1 = '011', X2 = '101', X3 = '110'. Y beams the same. '0' = cut.
const steps = [
  { name: 'at the start', run: async () => {}, text: 'cell (0,0) · home', cell: [0, 0] },
  { name: 'drone cuts X1', run: () => cutBeam('011', '111'), text: 'cell (1,0)', cell: [1, 0] },
  { name: 'cuts X1 AGAIN (moving back)', run: () => cutBeam('011', '111'), text: 'cell (0,0) · home', cell: [0, 0] },
  { name: 'forward: X1', run: () => cutBeam('011', '111'), text: 'cell (1,0)', cell: [1, 0] },
  { name: 'then X2', run: () => cutBeam('101', '111'), text: 'cell (2,0)', cell: [2, 0] },
  { name: 'then Y1', run: () => cutBeam('111', '011'), text: 'cell (2,1)', cell: [2, 1] },
  { name: 'then Y2', run: () => cutBeam('111', '101'), text: 'cell (2,2)', cell: [2, 2] },
  { name: 'Y2 again (back one row)', run: () => cutBeam('111', '101'), text: 'cell (2,1)', cell: [2, 1] },
]
for (const step of steps) {
  const start = Date.now()
  await step.run()
  try {
    await page.waitForFunction((want) => document.querySelector('.laser-position')?.textContent === want, { timeout: 3000 }, step.text)
    const ok = await markerAt(...step.cell)
    check(ok, `${step.name.padEnd(30)} -> "${step.text}", marker in cell (${step.cell}) (${Date.now() - start} ms)`)
  } catch {
    const shown = await page.$eval('.laser-position', (e) => e.textContent).catch(() => '?')
    check(false, `${step.name.padEnd(30)} -> expected "${step.text}", page shows "${shown}"`)
  }
}

// the last move is written down, and nothing about intruders is left on the page
const move = await page.evaluate(() => [...document.querySelectorAll('.kv, .card')].map((e) => e.textContent).join(' '))
check(/y1 crossed back|y1 crossed forward/.test(move), 'the page shows the last move (for example "y1 crossed back")')
check(!/intruder|someone/i.test(await page.evaluate(() => document.body.innerText)), 'no "intruder" / "someone" wording on the Laser grid page')

// the Drones page: no "send to intruder", and a Real drone option when adding one
await page.goto(WEB + '/drones')
await page.waitForSelector('.drone-grid', { timeout: 8000 })
const droneText = await page.evaluate(() => document.body.innerText)
check(!/intruder/i.test(droneText), 'Drones page has no "intruder" button or text')
await page.evaluate(() => { const b = [...document.querySelectorAll('button')].find((x) => /Add drone/.test(x.textContent)); if (b) b.click() })
await sleep(500)
check(await page.evaluate(() => /Real drone/.test(document.body.innerText)), 'Add drone dialog offers "Real drone"')

await page.screenshot({ path: 'laser-test-result.png' })
console.log(`\n${passed} passed, ${failed} failed. Screenshot: laser-test-result.png`)
await browser.close()
clearInterval(heartbeat)
udp.close()
process.exit(failed ? 1 : 0)
