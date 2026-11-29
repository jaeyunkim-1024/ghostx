// 주소 ?theme=light|dark 와 ?키=값 을 화면에 반영 (render_banners.py 가 넘김)
(function () {
  var q = new URLSearchParams(location.search);
  document.documentElement.dataset.theme = q.get('theme') || 'dark';
  if (q.get('layout')) document.documentElement.classList.add(q.get('layout'));   // m = 폰 폭(README <picture> max-width)
  document.querySelectorAll('[data-p]').forEach(function (el) {
    var v = q.get(el.getAttribute('data-p'));
    if (v !== null) el.textContent = v;
  });
  document.querySelectorAll('[data-cls]').forEach(function (el) {
    var v = q.get(el.getAttribute('data-cls'));
    if (v) el.classList.add(v);
  });
})();
