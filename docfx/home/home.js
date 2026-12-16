// The HTML player works on its own. Enhance it with scene selection when JS is available.
const player = document.querySelector('.jp-player')
const video = player.querySelector('video')
const film = player.querySelector('.jp-film')
const toggle = player.querySelector('.jp-toggle')
const caption = player.querySelector('.jp-caption')
const time = player.querySelector('.jp-time span')
const progress = player.querySelector('.jp-progress')
const scenes = [...player.querySelectorAll('[data-start]')]
const status = player.querySelector('[aria-live]')
let current = scenes[0]
let frame

function updatePosition() {
  const elapsed = video.currentTime
  const scene = scenes.findLast(button => elapsed >= Number(button.dataset.start))
  if (scene && scene !== current) {
    current.removeAttribute('aria-current')
    current = scene
    current.setAttribute('aria-current', 'true')
    status.textContent = current.dataset.name
    player.querySelector('.jp-scene').textContent = current.dataset.name
  }
  progress.style.transform = `scaleX(${elapsed / video.duration || 0})`
}

function tick() {
  updatePosition()
  frame = requestAnimationFrame(tick)
}

function updateControls() {
  const playing = !video.paused && !video.ended
  const action = playing ? 'Pause' : video.ended ? 'Replay' : video.currentTime ? 'Resume' : 'Play'
  film.setAttribute('aria-label', action + ' JitterDemo')
  toggle.setAttribute('aria-label', action + ' JitterDemo')
  toggle.firstElementChild.className = playing ? 'bi bi-pause-fill' : video.ended ? 'bi bi-arrow-counterclockwise' : 'bi bi-play-fill'
  caption.hidden = playing
  if (video.duration) {
    const format = seconds => '0:' + String(Math.floor(seconds)).padStart(2, '0')
    const elapsed = video.currentTime && !video.ended ? format(video.currentTime) + ' / ' : ''
    time.textContent = elapsed + format(video.duration)
  }
  cancelAnimationFrame(frame)
  if (playing) tick()
  else updatePosition()
}

async function playFrom(seconds) {
  // A seek before metadata loads sets the start position for the first play.
  if (seconds !== undefined) video.currentTime = seconds
  try {
    await video.play()
  } catch (error) {
    if (error.name === 'AbortError') return
    // Let the browser handle unsupported formats or a blocked play request.
    film.hidden = true
    player.querySelector('figcaption').hidden = true
    video.controls = true
  }
}

function togglePlayback() {
  if (video.paused) playFrom(video.ended ? 0 : undefined)
  else video.pause()
}

for (const scene of scenes) {
  scene.addEventListener('click', () => playFrom(Number(scene.dataset.start)))
}
film.addEventListener('click', togglePlayback)
toggle.addEventListener('click', togglePlayback)
for (const event of ['playing', 'pause', 'seeked', 'ended']) {
  video.addEventListener(event, updateControls)
}
window.addEventListener('pagehide', () => video.pause())

video.controls = false
film.hidden = false
player.querySelector('figcaption').hidden = false

// Keep the one-line install command independent of DocFX's syntax highlighter.
const command = document.querySelector('.jp-command code')
const copy = document.querySelector('.jp-command button')
const result = document.querySelector('.jp-command [role="status"]')
let resetCopy

copy.hidden = false
copy.addEventListener('click', async () => {
  try {
    await navigator.clipboard.writeText(command.textContent)
    copy.firstElementChild.className = 'bi bi-check-lg'
    result.textContent = 'Installation command copied.'
  } catch {
    window.getSelection().selectAllChildren(command)
    result.textContent = 'Installation command selected for copying.'
  }
  clearTimeout(resetCopy)
  resetCopy = setTimeout(() => {
    copy.firstElementChild.className = 'bi bi-copy'
    result.textContent = ''
  }, 1600)
})
