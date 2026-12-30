'use strict'
const $ = selector => document.querySelector(selector)
const all = selector => Array.from(document.querySelectorAll(selector))
const languageMenu = $('#languages')
const languageButton = $('.locale-trigger')
const mast = $('.mast')
const menu = $('.hamburger')
const dialog = $('#viewer')
const shots = all('[data-shot]')
const video = $('video')
const large = $('#large')
const viewport = $('.viewport')
const words = (en, zh) => document.documentElement.lang === 'zh-CN' ? zh : en
let currentShot = 0
let returnFocus

function setLanguage(lang, mode) {
  document.documentElement.lang = lang === 'zh' ? 'zh-CN' : 'en'
  document.title = words('AGY Tray — Antigravity sessions in the Windows tray', 'AGY Tray · Antigravity 的 Windows 托盘助手')
  $('meta[name="description"]').content = words(
    'Check task status, find recent Antigravity sessions and bring back your windows from the Windows system tray. Open source for Windows 10 and 11 x64.',
    '右键打开 Windows 托盘，查看 Antigravity 会话状态、搜索标题、跳回会话，或一键恢复隐藏窗口。开源，支持 Windows 10 和 11 x64。'
  )
  for (const attr of ['aria-label', 'alt', 'href', 'src']) {
    for (const node of all('[data-zh-' + attr + ']')) {
      const enKey = 'data-en-' + attr
      if (!node.hasAttribute(enKey)) node.setAttribute(enKey, node.getAttribute(attr))
      const value = node.getAttribute('data-' + lang + '-' + attr)
      if (value !== node.getAttribute(attr)) node.setAttribute(attr, value)
    }
  }
  all('[data-lang]').forEach(el => el.setAttribute('aria-pressed', el.dataset.lang === mode))
}

function showLanguages(open) {
  languageMenu.hidden = !open
  languageButton.setAttribute('aria-expanded', open)
}
function showNav(open) {
  mast.classList.toggle('open', open)
  menu.setAttribute('aria-expanded', open)
}
function selectLanguage(mode) {
  const previous = document.activeElement
  const url = new URL(location.href)
  if (mode === 'auto') url.searchParams.delete('lang')
  else url.searchParams.set('lang', mode)
  try {
    if (mode === 'auto') localStorage.removeItem(languageKey)
    else localStorage.setItem(languageKey, mode)
  } catch {}
  try { history.replaceState(history.state, '', url.href) } catch {}
  setLanguage(mode === 'auto' ? browserLang() : mode, mode)
  showLanguages(false)
  if (languageMenu.contains(previous)) languageButton.focus({preventScroll: true})
}

function arrowIndex(event, list, index) {
  let next = index
  switch (event.key) {
    case 'Home': next = 0; break
    case 'End': next = list.length - 1; break
    case 'ArrowDown':
    case 'ArrowRight': next = (index + 1) % list.length; break
    case 'ArrowUp':
    case 'ArrowLeft': next = (index + list.length - 1) % list.length; break
    default: return null
  }
  event.preventDefault()
  return next
}

function initNavigation() {
  const requested = new URL(location.href).searchParams.get('lang')
  let stored
  try { stored = localStorage.getItem(languageKey) } catch {}
  const mode = [requested,stored].find(v => v === 'zh' || v === 'en') || 'auto'
  setLanguage(initialLang(), mode)
  const choices = all('[data-lang]')
  languageButton.addEventListener('click', () => {
    showNav(false)
    showLanguages(languageMenu.hidden)
  })
  languageButton.addEventListener('keydown', event => {
    if(event.key === 'ArrowDown') {
      event.preventDefault()
      showLanguages(true)
      choices[0].focus()
    }
  })
  choices.forEach((button,index) => {
    button.addEventListener('click', () => selectLanguage(button.dataset.lang))
    button.addEventListener('keydown', e => {
      const next = arrowIndex(e, choices, index)
      if (next !== null) choices[next].focus()
    })
  })
  menu.addEventListener('click', () => {
    const open = !mast.classList.contains('open')
    showLanguages(false)
    showNav(open)
    if (open) $('nav a').focus({preventScroll:true})
  })
  const dismiss = e => {
    if (!e.target.closest('.locale')) showLanguages(false)
    if (!e.target.closest('nav, .hamburger')) showNav(false)
  }
  document.addEventListener('click', dismiss)
  document.addEventListener('focusin', dismiss)
  $('nav').addEventListener('click', e => {
    if (e.target.closest('a')) showNav(false)
  })
  document.addEventListener('keydown', e => {
    if(e.key !== 'Escape') return
    if(!languageMenu.hidden) {
      showLanguages(false)
      languageButton.focus()
    } else if(mast.classList.contains('open')) {
      showNav(false)
      menu.focus()
    }
  })
  window.addEventListener('languagechange', () => {
    if ($('[data-lang=auto]').getAttribute('aria-pressed') === 'true') setLanguage(browserLang(), 'auto')
  })
}

function initControls() {
  const signals = all('[data-state]')
  signals.forEach((button,i) => {
    button.addEventListener('click', () => {
      const selected = button.getAttribute('aria-pressed') !== 'true'
      signals.forEach(el => el.setAttribute('aria-pressed', el === button && selected))
      if (selected) {
        document.body.dataset.active = i
        $('.active-row').style.setProperty('--row', i)
        const bounds = $('.display').getBoundingClientRect()
        if (bounds.top < 0 || bounds.bottom > innerHeight) $('.display').scrollIntoView({block:'center'})
      } else delete document.body.dataset.active
    })
  })
  function group(selector, isTab) {
    const buttons = all(selector)
    const choose = index => buttons.forEach((button,i) => {
      const selected = i === index
      button.setAttribute(isTab ? 'aria-selected' : 'aria-expanded', selected)
      if (isTab) button.tabIndex = selected ? 0 : -1
      else button.setAttribute('aria-disabled',selected)
      document.getElementById(button.getAttribute('aria-controls')).hidden = !selected
    })
    buttons.forEach((button,i) => {
      button.addEventListener('click', () => {
        const offset = button.getBoundingClientRect().top
        choose(i)
        if (!isTab && matchMedia('(max-width:740px)').matches) {
          const after = button.getBoundingClientRect().top
          if (after < 0 || offset > innerHeight * .42) button.scrollIntoView({block:'start'})
        }
      })
      button.addEventListener('keydown', e => {
        const next = arrowIndex(e, buttons, i)
        if(next !== null) {
          choose(next)
          buttons[next].focus()
        }
      })
    })
    choose(0)
  }
  group('.feature button', false)
  group('[role=tab]', true)
}

function resetZoom() {
  viewport.classList.remove('magnified')
  $('#zoom').setAttribute('aria-pressed','false')
  viewport.scrollTop = viewport.scrollLeft = 0
}
function toggleZoom() {
  if (viewport.classList.contains('magnified')) return resetZoom()
  viewport.classList.add('magnified')
  $('#zoom').setAttribute('aria-pressed','true')
  viewport.scrollLeft = (viewport.scrollWidth - viewport.clientWidth) / 2
}
function slide(index) {
  currentShot = (index + shots.length) % shots.length
  const img = shots[currentShot].querySelector('img')
  resetZoom()
  large.src = img.src
  large.alt = img.alt
  $('#modal-title').textContent = (currentShot + 1) + ' / ' + shots.length + '　' + img.alt
}

function initViewer() {
  if (!dialog.showModal) return
  function open(event, isVideo) {
    if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return
    event.preventDefault()
    returnFocus = event.currentTarget
    video.hidden = $('#video-alt').hidden = !isVideo
    large.hidden = $('.controls').hidden = isVideo
    if (isVideo) {
      $('#modal-title').textContent = words('30s demo · Chinese', '30 秒演示')
      video.src = returnFocus.href
      video.play().catch(() => {})
    } else slide(shots.indexOf(returnFocus))
    dialog.showModal()
  }
  shots.forEach(el => el.addEventListener('click', e => open(e, false)))
  $('.play-demo').addEventListener('click', e => open(e,true))
  dialog.addEventListener('keydown', e => {
    if (large.hidden || viewport.classList.contains('magnified')) return
    if (e.key === 'ArrowLeft') slide(currentShot - 1)
    if (e.key === 'ArrowRight') slide(currentShot + 1)
  })
  dialog.addEventListener('click', e => {
    if (e.target === dialog) dialog.close()
  })
  $('.dismiss').addEventListener('click', () => dialog.close())
  $('#prev').addEventListener('click', () => slide(currentShot - 1))
  $('#next').addEventListener('click', () => slide(currentShot + 1))
  $('#zoom').addEventListener('click', toggleZoom)
  large.addEventListener('click', toggleZoom)
  dialog.addEventListener('close', () => {
    resetZoom()
    if (video.hasAttribute('src')) {
      video.pause()
      video.removeAttribute('src')
      video.load()
    }
    returnFocus.focus({preventScroll:true})
  })
}

function initCopy() {
  let timer
  const notice = $('#notice')
  for (const button of all('.command button')) {
    button.addEventListener('click', async () => {
      const code = button.previousElementSibling
      try {
        await navigator.clipboard.writeText(code.textContent)
        button.classList.add('copied')
        setTimeout(() => button.classList.remove('copied'),1800)
        notice.textContent = words('Command copied','命令已复制')
      } catch {
        const range = document.createRange()
        range.selectNodeContents(code)
        const selection = window.getSelection()
        selection.removeAllRanges()
        selection.addRange(range)
        notice.textContent = words('Command selected. Copy it manually.','命令已选中，请手动复制')
      }
      clearTimeout(timer)
      timer = setTimeout(() => { notice.textContent = '' },2500)
    })
  }
}

function nightSky() {
  let seed = 4096
  const random = () => ((seed = Math.imul(48271,seed) >>> 0) / 4294967296)
  const stars = $('.stars')
  const markers = [[5,33,12],[42,13,12],[49.6,46,24],[88,19,16],[94,54,21],[40,67,14],[54,68,11],[24,8,8],[74,10,9]]
  const group = document.createDocumentFragment()
  for (let i = 0; i < 178; i++) {
    const star = document.createElement('i')
    const [x,y,w] = markers[i] || [100 * random(), 96 * random(), random() > .85 ? 3 : 2]
    if (markers[i]) {
      star.className = 'spark'
      star.style.color = i % 2 === 0 ? 'var(--gold)' : 'var(--cyan)'
    }
    star.style.left = x + '%'
    star.style.top = y + '%'
    star.style.width = star.style.height = w + 'px'
    star.style.opacity = markers[i] ? '.94' : String(.14 + random() * .52)
    star.style.animationDelay = -8 * random() + 's'
    group.append(star)
  }
  stars.append(group)
}

initNavigation()
initControls()
initViewer()
initCopy()
nightSky()
document.documentElement.classList.remove('no-js')
