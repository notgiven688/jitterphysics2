// Use the reader's DocFX theme in an article and the system theme when opened directly.
function setupArticleDemo(redraw) {
  const system = matchMedia('(prefers-color-scheme: dark)')
  const frame = window.frameElement
  const host = frame?.ownerDocument.documentElement
  const root = document.documentElement

  function applyTheme() {
    root.style.colorScheme = host?.dataset.bsTheme || (system.matches ? 'dark' : 'light')
    redraw()
  }

  if (frame?.classList.contains('doc-demo')) {
    new MutationObserver(applyTheme).observe(host, {
      attributes: true, attributeFilter: ['data-bs-theme']
    })
    // Let the canvas and wrapping controls determine the height without a nested scrollbar.
    root.style.overflow = 'hidden'
    new ResizeObserver(([entry]) => {
      frame.height = Math.ceil(entry.contentRect.height)
    }).observe(document.body)
  }
  system.addEventListener('change', applyTheme)
  applyTheme()
}
