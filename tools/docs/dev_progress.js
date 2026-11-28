const LABEL = {done:'완료', doing:'진행중', todo:'To-do'};
function rangeTxt(a,b){ return a===b ? a+'일' : a+'~'+b+'일'; }
function countOf(tasks){ const c={done:0,doing:0,todo:0}; tasks.forEach(t=>c[t.s]++); return c; }
function tagOf(c){ return (c.doing+c.todo===0)?'done':(c.done+c.doing>0?'doing':'todo'); }
function bars(c,cls){ const n=c.done+c.doing+c.todo||1;
  return `<div class="${cls}"><i class="pd" style="width:${c.done/n*100}%;background:var(--done)"></i><i class="pg" style="width:${c.doing/n*100}%;background:var(--doing)"></i></div>`; }
function cntTxt(c){ return `완료 ${c.done} · 진행중 ${c.doing} · To-do ${c.todo}`; }
function secCount(sec){ const c={done:0,doing:0,todo:0}; sec.areas.forEach(a=>{const k=countOf(a.tasks);c.done+=k.done;c.doing+=k.doing;c.todo+=k.todo;}); return c; }

const root=document.getElementById('root');
SECTIONS.forEach((sec,si)=>{
  const sc=secCount(sec);
  let h=`<div class="sec" id="${sec.id}"><h2>${sec.title}</h2><p class="sd">${sec.desc} · 영역 ${sec.areas.length}개 · ${cntTxt(sc)} · 남은 약 <b>${rangeTxt(sec.days[0],sec.days[1])}</b></p>`;
  sec.areas.forEach((a,ai)=>{
    const k=countOf(a.tasks), tag=tagOf(k);
    h+=`<details class="area${tag==='done'?' is-done':''}"><summary><span class="ar">▶</span><span class="at"><span class="no">${si===0?'공통':si+'차'}-${ai+1}</span>${a.title}</span>
      <span class="b s-${tag}">${LABEL[tag]}</span>${bars(k,'mini')}<span class="am">${cntTxt(k)}</span></summary>`;
    a.tasks.forEach(t=>{
      h+=`<details class="task${t.s==='done'?' is-done':''}"><summary><span class="ar">▶</span><span class="b s-${t.s}">${LABEL[t.s]}</span><span class="tt">${t.t}</span></summary><div class="dd">${t.d}</div></details>`;
    });
    h+=`</details>`;
  });
  h+=`</div>`;
  root.insertAdjacentHTML('beforeend',h);
});

const sum=document.getElementById('sum');
const C=SECTIONS.map(secCount);
SECTIONS.forEach((s,i)=>{
  sum.insertAdjacentHTML('beforeend',`<div class="c"><div class="k">${s.title}</div><div class="v">${rangeTxt(s.days[0],s.days[1])}</div>${bars(C[i],'prog')}<div class="cnt">${cntTxt(C[i])}</div></div>`);
});
const t={done:C[0].done+C[1].done,doing:C[0].doing+C[1].doing,todo:C[0].todo+C[1].todo};
sum.insertAdjacentHTML('beforeend',`<div class="c total"><div class="k">1차 배포까지 (공통 + 1차)</div><div class="v">${rangeTxt(SECTIONS[0].days[0]+SECTIONS[1].days[0],SECTIONS[0].days[1]+SECTIONS[1].days[1])}</div>${bars(t,'prog')}<div class="cnt">${cntTxt(t)}</div></div>`);

function toggleAreas(open){ document.querySelectorAll('details.area').forEach(d=>d.open=open); }
function hideDone(on){ document.body.classList.toggle('hide-done',on); }
