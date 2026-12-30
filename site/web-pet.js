(() => {
  "use strict";

  const toggleBtn = document.getElementById("web-pet-toggle");
  const stage = document.getElementById("web-pet-stage");
  const buddy = document.getElementById("web-pet-buddy");
  const img = document.getElementById("web-pet-img");
  const bubble = document.getElementById("web-pet-bubble");
  if (!toggleBtn || !stage || !buddy || !img || !bubble) return;

  const FORM_SRCS = {
    clay: "assets/img/hero-clay.png",
    bean: "assets/img/form-bean.png",
    "2d": "assets/img/form-2d.png"
  };
  const CHIRPS = ["Gugu!", "咕嘎♪", "Pat!", "咕噜噜~"];

  let active = false;
  let rafId = 0;
  let x = Math.max(40, window.innerWidth - 150);
  let y = Math.max(120, window.innerHeight - 140);
  let targetX = x;
  let targetY = y;
  let facing = 1;
  let stepPhase = 0;
  let hop = 0;
  let chirpTimer = 0;

  function applyTransform() {
    const waddleRot = hop > 0.02 ? Math.sin(hop * Math.PI * 2) * 10 : Math.sin(stepPhase) * 6;
    const hopY = hop > 0.01 ? -Math.sin(hop * Math.PI) * 30 : -Math.abs(Math.sin(stepPhase)) * 5;
    buddy.style.transform = `translate3d(${(x - 42).toFixed(1)}px, ${(y - 42 + hopY).toFixed(1)}px, 0) scaleX(${facing}) rotate(${waddleRot.toFixed(1)}deg)`;
  }

  function chirp() {
    hop = 1;
    bubble.textContent = CHIRPS[Math.floor(Math.random() * CHIRPS.length)];
    bubble.hidden = false;
    clearTimeout(chirpTimer);
    chirpTimer = setTimeout(() => { bubble.hidden = true; }, 1100);
    window.dispatchEvent(new CustomEvent("gugu:pet-chirp"));
  }

  function tick() {
    if (!active) return;
    const reduced = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    const dx = targetX - x;
    const dy = targetY - y;
    const dist = Math.hypot(dx, dy);

    if (!reduced && dist > 38) {
      const speed = Math.min(7.5, Math.max(2.2, dist * 0.055));
      x += (dx / dist) * speed;
      y += (dy / dist) * speed;
      if (Math.abs(dx) > 6) facing = dx > 0 ? 1 : -1;
      stepPhase += 0.24;
    } else {
      stepPhase *= 0.85;
    }

    if (hop > 0) {
      hop = Math.max(0, hop - 0.045);
    }

    // Clamp cleanly inside viewport
    x = Math.min(window.innerWidth - 46, Math.max(46, x));
    y = Math.min(window.innerHeight - 46, Math.max(92, y));
    applyTransform();
    rafId = requestAnimationFrame(tick);
  }

  function setActive(next) {
    active = next;
    toggleBtn.setAttribute("aria-pressed", active ? "true" : "false");
    stage.hidden = !active;
    window.dispatchEvent(new CustomEvent("gugu:web-pet-state", { detail: { active } }));

    if (active) {
      const heroRect = document.getElementById("hero-stage")?.getBoundingClientRect();
      if (heroRect && heroRect.width > 0 && heroRect.top < window.innerHeight && heroRect.bottom > 0) {
        x = heroRect.left + heroRect.width / 2;
        y = heroRect.top + heroRect.height / 2;
      } else {
        x = window.innerWidth - 110;
        y = window.innerHeight - 110;
      }
      targetX = Math.max(90, x - 90);
      targetY = Math.min(window.innerHeight - 90, y + 40);
      chirp();
      cancelAnimationFrame(rafId);
      rafId = requestAnimationFrame(tick);
    } else {
      cancelAnimationFrame(rafId);
    }
  }

  toggleBtn.addEventListener("click", () => setActive(!active));
  buddy.addEventListener("click", (e) => {
    e.stopPropagation();
    chirp();
  });

  window.addEventListener("pointermove", (e) => {
    if (!active) return;
    targetX = e.clientX;
    targetY = e.clientY + 34;
  }, { passive: true });

  window.addEventListener("keydown", (e) => {
    if (e.key === "Escape" && active) setActive(false);
  });

  window.addEventListener("gugu:form-change", (e) => {
    const form = e.detail?.form;
    if (form && FORM_SRCS[form]) {
      img.src = FORM_SRCS[form];
    }
  });
})();
