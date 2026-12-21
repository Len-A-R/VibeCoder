// Runs in the same opaque sandbox as the supplied preview. Keep all variants alive.
(() => {
  function install(group) {
    const pages = Array.from(group.children).filter(el => el.hasAttribute('data-variant'));
    if (pages.length < 2 || group.hasAttribute('data-vc-index')) return;
    const bar = document.createElement('div');
    bar.setAttribute('data-vc-variants', '');
    bar.style.cssText = 'display:block;position:sticky;top:0;z-index:1000;isolation:isolate';
    const ui = bar.attachShadow({mode: 'open'});
    ui.innerHTML = `
      <style>
        :host{container-type:inline-size}
        nav{font:13px/1.35 "Segoe UI",system-ui,sans-serif;display:flex;align-items:center;
            gap:6px;padding:7px 5px;background:light-dark(#fff,#212629);
            border-bottom:1px solid light-dark(#dce3e9,#3b474f);color:light-dark(#24344a,#ecf0f3)}
        button,select{font:inherit;color:inherit;background:transparent;cursor:pointer;min-height:32px;
            padding:5px 10px;border:0;border-radius:7px}
        button:hover{background:light-dark(#eef3f6,#333b42)}
        button:focus-visible,select:focus-visible{outline:2px solid light-dark(#00766e,#78dacb);outline-offset:-2px}
        .choices{display:flex;align-items:center;gap:3px;flex:1;min-width:0}
        .choices button{white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
        [aria-pressed=true],[aria-pressed=true]:hover,select{font-weight:600;background:light-dark(#deefec,#17453f);color:light-dark(#05665d,#98e9dd)}
        select{display:none;min-width:0;flex:1;width:0}
        .arrow{display:grid;place-items:center;flex:none;width:32px;padding:0}
        .arrow svg{width:16px;height:16px}
        output{white-space:nowrap;font-size:12px;font-variant-numeric:tabular-nums;color:light-dark(#526178,#c1cbd4)}
        .many .choices{display:none}.many select{display:block}
        @container (max-width:510px){.choices{display:none}select{display:block}}
        @container (max-width:260px){output{display:none}}
        @media(pointer:coarse){button,select{min-height:44px}.arrow{width:44px}select{font-size:16px}}
      </style>
      <nav><div class="choices"></div><select></select>
        <button type="button" class="arrow"><svg viewBox="0 0 16 16" aria-hidden="true"><path d="M10 3L5 8L10 13" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round"/></svg></button>
        <output aria-live="polite"></output>
        <button type="button" class="arrow"><svg viewBox="0 0 16 16" aria-hidden="true"><path d="M6 3L11 8L6 13" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round"/></svg></button>
      </nav>`;
    const nav = ui.querySelector('nav');
    const choices = ui.querySelector('.choices');
    const select = ui.querySelector('select');
    const count = ui.querySelector('output');
    const [prev,next] = ui.querySelectorAll('.arrow');
    const title = group.getAttribute('aria-label') || 'Варианты макета';
    nav.setAttribute('aria-label', title);
    select.setAttribute('aria-label', title);
    prev.title = group.dataset.previousLabel || 'Предыдущий вариант';
    next.title = group.dataset.nextLabel || 'Следующий вариант';
    prev.setAttribute('aria-label',prev.title);
    next.setAttribute('aria-label',next.title);
    let active = Math.max(0,pages.findIndex(page => !page.hidden));
    const buttons = pages.map((page,i) => {
      const label = page.dataset.variant.trim() || 'Вариант ' + (i+1);
      const button = document.createElement('button');
      button.type = 'button';
      button.textContent = button.title = label;
      button.addEventListener('click',() => show(i));
      choices.append(button);
      select.add(new Option(label,String(i)));
      return button;
    });
    if (pages.length > 3 || buttons.some(b => b.title.length > 34)) nav.classList.add('many');
    function show(i,scroll=true) {
      if (!Number.isInteger(i) || i<0 || i>=pages.length) return;
      active=i;
      pages.forEach((page,n) => {
        page.hidden = n!==i;
        buttons[n].setAttribute('aria-pressed',String(n===i));
      });
      select.selectedIndex=i;
      group.dataset.vcIndex=String(i);
      count.textContent=(i+1)+' / '+pages.length;
      if (scroll) {
        if (group.getBoundingClientRect().top<0) group.scrollIntoView({block:'start'});
        window.dispatchEvent(new Event('resize'));
      }
    }
    const step = delta => (active+delta+pages.length)%pages.length;
    prev.addEventListener('click',()=>show(step(-1)));
    next.addEventListener('click',()=>show(step(1)));
    select.addEventListener('change',()=>show(select.selectedIndex));
    nav.addEventListener('keydown',e => {
      if (e.target===select || e.altKey || e.ctrlKey || e.metaKey) return;
      if (e.key!=='ArrowLeft' && e.key!=='ArrowRight') return;
      e.preventDefault();
      show(step(e.key==='ArrowLeft'?-1:1));
      if (choices.contains(e.target)) buttons[active].focus({preventScroll:true});
    });
    group.prepend(bar);
    show(active,false);
  }
  function start() {
    const style=document.createElement('style');
    style.textContent='.viz-carousel[data-vc-index] > [data-variant][hidden]{display:none!important}';
    document.head.append(style);
    document.querySelectorAll('.viz-carousel').forEach(install);
  }
  if (document.readyState==='loading') document.addEventListener('DOMContentLoaded',start,{once:true});
  else start();
})();