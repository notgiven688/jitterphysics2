// The HTML player works on its own. Enhance it with scene selection when JS is available.
const player = document.querySelector('.jp-player')
const video = player.querySelector('video')
const toggle = player.querySelector('.jp-toggle')
const controls = player.querySelector('.jp-controls')
const caption = player.querySelector('figcaption')
const time = player.querySelector('.jp-time')
const seek = controls.querySelector('input')
const scenes = [...document.querySelectorAll('.jp-scenes button')]
let current
let frame

const format = seconds => '0:' + String(Math.floor(seconds)).padStart(2, '0')

function updatePosition() {
  const elapsed = video.currentTime
  const scene = scenes.findLast(button => elapsed >= Number(button.dataset.start))
  if (scene && scene !== current) {
    current?.removeAttribute('aria-current')
    current = scene
    current.setAttribute('aria-current', 'true')
    const noteId = current.getAttribute('aria-describedby')
    for (const note of caption.children) note.setAttribute('aria-hidden', note.id !== noteId)
  }
  seek.valueAsNumber = elapsed
  const position = format(elapsed) + ' / ' + format(Number(seek.max))
  if (time.textContent !== position) time.textContent = position
}

function tick() {
  updatePosition()
  frame = requestAnimationFrame(tick)
}

function updateControls() {
  const playing = !video.paused && !video.ended
  const action = playing ? 'Pause' : video.ended ? 'Replay' : video.currentTime ? 'Resume' : 'Play'
  toggle.setAttribute('aria-label', action + ' JitterDemo')
  toggle.firstElementChild.className = playing ? 'bi bi-pause-fill' : video.ended ? 'bi bi-arrow-counterclockwise' : 'bi bi-play-fill'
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
    video.removeEventListener('click', togglePlayback)
    controls.hidden = true
    video.addEventListener('timeupdate', updatePosition)
    video.controls = true
  }
}

function togglePlayback() {
  if (video.paused) playFrom(video.ended ? 0 : undefined)
  else video.pause()
}

for (const scene of scenes) {
  scene.disabled = false
  scene.addEventListener('click', () => playFrom(Number(scene.dataset.start)))
}
video.addEventListener('loadedmetadata', () => {
  seek.max = video.duration
  updatePosition()
})
seek.addEventListener('input', () => {
  // The first interaction can be a seek while the poster is still showing.
  video.preload = 'metadata'
  video.currentTime = seek.valueAsNumber
  updatePosition()
})
video.addEventListener('click', togglePlayback)
toggle.addEventListener('click', togglePlayback)
for (const event of ['playing', 'pause', 'seeked', 'ended']) {
  video.addEventListener(event, updateControls)
}
window.addEventListener('pagehide', () => video.pause())

video.controls = false
controls.hidden = false
updatePosition()
caption.hidden = false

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
