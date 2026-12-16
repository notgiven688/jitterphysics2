// DocFX builds the navigation and breadcrumbs asynchronously from the TOCs.
function onRender(container, selector, setup) {
  if (!container) return
  const ready = () => {
    const element = container.querySelector(selector)
    if (!element) return
    observer.disconnect()
    setup(element)
  }
  const observer = new MutationObserver(ready)
  observer.observe(container, { childList: true, subtree: true })
  ready()
}

function setupNavigation() {
  document.getElementById('logo').alt = 'Jitter Physics 2'
  document.getElementById('autocollapse').setAttribute('aria-label', 'Main navigation')
  const toc = document.querySelector('meta[name="docfx:tocrel"]').content
  const section = new URL('.', new URL(toc, location.href)).pathname

  // The default longest-prefix match ties for Guides and its nested Articles directory.
  const navbar = document.getElementById('navbar')
  onRender(navbar, '.navbar-nav', menu => {
    const links = [...menu.querySelectorAll('a')]
    const current = links.find(link => new URL('.', link.href).pathname === section)
    if (current) {
      for (const link of links) {
        link.classList.toggle('active', link === current)
        if (link === current) link.setAttribute('aria-current', 'page')
        else link.removeAttribute('aria-current')
      }
    }

    onRender(document.getElementById('breadcrumb'), 'ol', list => {
      // Section headings with no page of their own should not reload the current page.
      list.querySelectorAll('a[href=""]').forEach(link => link.replaceWith(link.textContent))
      if (current && list.querySelector('a')?.href !== current.href) {
        const item = document.createElement('li')
        item.className = 'breadcrumb-item'
        const link = document.createElement('a')
        link.href = current.href
        link.textContent = current.textContent
        item.append(link)
        list.prepend(item)
      }
      if (document.body.dataset.yamlMime === 'ManagedReference') {
        const item = document.createElement('li')
        item.className = 'breadcrumb-item'
        item.textContent = 'Single precision'
        list.append(item)
      }
    })
  })
  onRender(navbar, '.icons .dropdown-toggle', picker => {
    for (const button of navbar.querySelectorAll('.icons .btn[title]')) {
      button.setAttribute('aria-label', button.title)
    }
    picker.href = '#'
    picker.setAttribute('role', 'button')
    picker.addEventListener('keydown', event => {
      if (event.key === ' ') {
        event.preventDefault()
        picker.click()
      }
    })
  })
}

function setupSearch() {
  const input = document.getElementById('search-query')
  if (!input) return
  input.placeholder = 'Search docs'
  input.setAttribute('aria-keyshortcuts', '/')
  input.addEventListener('input', () => {
    if (input.value) document.querySelector('.jp-player video')?.pause()
  })
  document.addEventListener('keydown', event => {
    if (event.ctrlKey || event.altKey || event.metaKey || event.defaultPrevented) return
    if (event.key === '/' && !event.target.matches('input, textarea, select, [contenteditable]')) {
      event.preventDefault()
      input.focus()
      input.select()
    } else if (event.key === 'Escape' && (input === document.activeElement || input.value)) {
      event.preventDefault()
      input.value = ''
      input.dispatchEvent(new Event('input'))
      input.blur()
    }
  })
}

function setupMembers() {
  // Cross-references point to a member heading or the overload anchor before it.
  function revealTarget() {
    const target = document.querySelector(':target')
    if (!target) return
    const member = target.matches('a[data-uid]') ? target.nextElementSibling : target.closest('.api-member')
    if (member?.matches('.api-member')) member.open = true
  }
  revealTarget()
  window.addEventListener('hashchange', revealTarget)
  // Reopening a collapsed member from the same permalink does not fire hashchange.
  document.addEventListener('click', event => {
    if (location.hash && event.target.closest('a')?.href === location.href) revealTarget()
  })

  let closed
  window.addEventListener('beforeprint', () => {
    closed = document.querySelectorAll('.api-member:not([open])')
    closed.forEach(member => { member.open = true })
  })
  window.addEventListener('afterprint', () => closed?.forEach(member => { member.open = false }))
}

export default {
  iconLinks: [
    { icon: 'github', href: 'https://github.com/notgiven688/jitterphysics2', title: 'GitHub' },
    { icon: 'box-seam', href: 'https://www.nuget.org/packages/Jitter2', title: 'NuGet' }
  ],
  start() {
    setupNavigation()
    setupSearch()
    if (document.querySelector('.api-member')) setupMembers()
  }
}
