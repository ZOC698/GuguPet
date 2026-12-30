import * as THREE from "three";
import { GLTFLoader } from "three/addons/loaders/GLTFLoader.js";
import { RoomEnvironment } from "three/addons/environments/RoomEnvironment.js";

(() => {
  const stage = document.getElementById("hero-stage");
  const canvas = document.getElementById("gugu-3d-canvas");
  if (!stage || !canvas || !window.crypto || !window.crypto.subtle) return;

  const prefersReduced = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
  let renderer;
  try {
    renderer = new THREE.WebGLRenderer({
      canvas,
      alpha: true,
      antialias: true,
      powerPreference: "high-performance"
    });
  } catch {
    return; // Gracefully keep crisp PNG fallback
  }

  renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2));
  renderer.outputColorSpace = THREE.SRGBColorSpace;
  renderer.toneMapping = THREE.ACESFilmicToneMapping;
  renderer.toneMappingExposure = 1.08;

  const scene = new THREE.Scene();
  const pmrem = new THREE.PMREMGenerator(renderer);
  const envTex = pmrem.fromScene(new RoomEnvironment(), 0.04).texture;
  scene.environment = envTex;

  const camera = new THREE.PerspectiveCamera(31, 1, 0.1, 20);
  camera.position.set(0, 0.64, 2.55);
  camera.lookAt(0, 0.56, 0);

  // Studio 3-point clay lighting + subtle bottom fill so foot-sole collector stamps read crisply when tilted
  const hemi = new THREE.HemisphereLight(0xfff9ef, 0x2548a8, 1.15);
  scene.add(hemi);

  const keyLight = new THREE.DirectionalLight(0xfff6e5, 1.65);
  keyLight.position.set(2.2, 3.2, 2.8);
  scene.add(keyLight);

  const rimLight = new THREE.DirectionalLight(0x93c5fd, 1.1);
  rimLight.position.set(-2.4, 2.1, -2.0);
  scene.add(rimLight);

  const fillLight = new THREE.DirectionalLight(0xffebb8, 0.72);
  fillLight.position.set(0, -1.8, 2.2);
  scene.add(fillLight);

  // Subtle floor shadow disc under Gugu (fades out when tilted up to inspect foot soles)
  const shadowCanvas = document.createElement("canvas");
  shadowCanvas.width = 128;
  shadowCanvas.height = 128;
  const sctx = shadowCanvas.getContext("2d");
  if (sctx) {
    const grad = sctx.createRadialGradient(64, 64, 8, 64, 64, 58);
    grad.addColorStop(0, "rgba(12, 18, 42, 0.42)");
    grad.addColorStop(1, "rgba(12, 18, 42, 0)");
    sctx.fillStyle = grad;
    sctx.fillRect(0, 0, 128, 128);
  }
  const shadowMat = new THREE.MeshBasicMaterial({
    map: new THREE.CanvasTexture(shadowCanvas),
    transparent: true,
    opacity: 1,
    depthWrite: false
  });
  const shadowDisc = new THREE.Mesh(new THREE.PlaneGeometry(0.95, 0.95), shadowMat);
  shadowDisc.rotation.x = -Math.PI / 2;
  shadowDisc.position.y = -0.014;
  scene.add(shadowDisc);

  const pivot = new THREE.Group();
  scene.add(pivot);

  let modelLoaded = false;
  let activeMode = "clay";
  let isDragging = false;
  let dragDistance = 0;
  let lastX = 0;
  let lastY = 0;
  let targetYaw = 0.14;
  let currentYaw = 0.14;
  let targetPitch = 0.03;
  let currentPitch = 0.03;
  let spinVelocity = 0;
  let patImpulse = 0;
  let isVisible = true;

  function resize() {
    const rect = stage.getBoundingClientRect();
    const w = Math.max(1, Math.floor(rect.width));
    const h = Math.max(1, Math.floor(rect.height));
    renderer.setSize(w, h, false);
    camera.aspect = w / h;
    camera.updateProjectionMatrix();
  }
  resize();
  window.addEventListener("resize", resize);

  const io = new IntersectionObserver((entries) => {
    isVisible = entries[0]?.isIntersecting ?? true;
  }, { threshold: 0.05 });
  io.observe(stage);

  // Decrypt protected web preview container strictly in memory and wipe temporary buffers
  const _sa = [191,23,215,41,39,31,157,31,231,233,94,249,103,211,144,116,0,26,45,28,130,222,132,24,96,98,195,184,34,42,90,216];
  const _sb = [69,138,90,154,129,114,230,215,31,151,237,26,249,219,183,233,165,174,202,90,80,177,73,177,154,238,195,249,191,82,53,69];

  async function loadProtectedStage() {
    try {
      const res = await fetch("assets/data/stage-preview.gugu", { credentials: "same-origin" });
      if (!res.ok) return;
      const raw = new Uint8Array(await res.arrayBuffer());
      if (raw.byteLength < 32 || raw[0] !== 0x47 || raw[1] !== 0x50 || raw[2] !== 0x32 || raw[3] !== 0x42) {
        return;
      }

      const iv = raw.subarray(4, 16);
      const cipherPayload = raw.subarray(16);
      const keyBytes = new Uint8Array(32);
      for (let i = 0; i < 32; i++) keyBytes[i] = _sa[i] ^ _sb[i];

      const cryptoKey = await window.crypto.subtle.importKey(
        "raw",
        keyBytes,
        { name: "AES-GCM" },
        false,
        ["decrypt"]
      );
      keyBytes.fill(0);

      const aad = new TextEncoder().encode("GuguPet-Stage-v2");
      const plainBuf = await window.crypto.subtle.decrypt(
        { name: "AES-GCM", iv, additionalData: aad },
        cryptoKey,
        cipherPayload
      );

      const loader = new GLTFLoader();
      loader.parse(
        plainBuf,
        "",
        (gltf) => {
          new Uint8Array(plainBuf).fill(0);
          const root = gltf.scene;
          root.traverse((obj) => {
            if (obj.isMesh && obj.material) {
              const mat = obj.material;
              if ("roughness" in mat) mat.roughness = Math.max(mat.roughness ?? 0.8, 0.78);
              if ("envMapIntensity" in mat) mat.envMapIntensity = 0.65;
              mat.needsUpdate = true;
            }
          });

          const box = new THREE.Box3().setFromObject(root);
          const center = box.getCenter(new THREE.Vector3());
          // Pivot around vertical center so tilting up/down rotates Gugu smoothly in place
          root.position.set(-center.x, -box.min.y - 0.56, -center.z);
          pivot.position.y = 0.56;
          pivot.add(root);

          modelLoaded = true;
          syncVisibility();
          renderer.render(scene, camera);
        },
        () => {
          new Uint8Array(plainBuf).fill(0);
        }
      );
    } catch {
      // Silently stay on crisp high-res PNG fallback
    }
  }
  loadProtectedStage();

  function syncVisibility() {
    const show3d = modelLoaded && activeMode === "clay";
    stage.classList.toggle("is-3d-active", show3d);
    canvas.classList.toggle("is-ready", show3d);
  }

  function triggerPatBounce() {
    patImpulse = 1;
    spinVelocity += 0.11;
  }

  canvas.addEventListener("pointerdown", (e) => {
    if (activeMode !== "clay" || !modelLoaded) return;
    isDragging = true;
    dragDistance = 0;
    lastX = e.clientX;
    lastY = e.clientY;
    canvas.setPointerCapture(e.pointerId);
  });

  canvas.addEventListener("pointermove", (e) => {
    if (!isDragging) return;
    const dx = e.clientX - lastX;
    const dy = e.clientY - lastY;
    dragDistance += Math.hypot(dx, dy);
    lastX = e.clientX;
    lastY = e.clientY;
    targetYaw += dx * 0.011;
    // Allow generous downward/upward tilt so visitors can flip Gugu to peek at her foot-sole collector stamps
    targetPitch = Math.max(-1.42, Math.min(0.45, targetPitch + dy * 0.009));
    spinVelocity = dx * 0.0025;
  });

  function endDrag(e) {
    if (!isDragging) return;
    isDragging = false;
    try { canvas.releasePointerCapture(e.pointerId); } catch {}
    if (dragDistance < 8) {
      triggerPatBounce();
      window.dispatchEvent(new CustomEvent("gugu:pat"));
    }
  }
  canvas.addEventListener("pointerup", endDrag);
  canvas.addEventListener("pointercancel", endDrag);

  window.addEventListener("gugu:form-change", (e) => {
    activeMode = e.detail?.form || "clay";
    if (activeMode === "clay") {
      patImpulse = 0.65;
    }
    syncVisibility();
  });

  window.addEventListener("gugu:pat-request", () => {
    if (activeMode === "clay" && modelLoaded) {
      triggerPatBounce();
    }
  });

  let prevTime = performance.now();
  function animate(now) {
    requestAnimationFrame(animate);
    if (!modelLoaded || activeMode !== "clay" || !isVisible) return;

    const dt = Math.min(0.05, (now - prevTime) / 1000);
    prevTime = now;
    const t = now * 0.001;

    const scrollFrac = Math.min(1, Math.max(0, window.scrollY / 520));
    const scrollYawOffset = prefersReduced ? 0 : scrollFrac * 0.85;

    if (!isDragging) {
      targetYaw += spinVelocity;
      spinVelocity *= Math.pow(0.08, dt);
      if (!prefersReduced) {
        targetYaw += dt * 0.22;
      }
    }

    currentYaw += (targetYaw + scrollYawOffset - currentYaw) * Math.min(1, dt * 10);
    currentPitch += (targetPitch - currentPitch) * Math.min(1, dt * 10);

    patImpulse = Math.max(0, patImpulse - dt * 2.8);
    const bounceY = prefersReduced ? 0 : Math.sin(patImpulse * Math.PI) * 0.14;
    const breathY = prefersReduced ? 0 : Math.sin(t * 2.3) * 0.018;
    const squish = prefersReduced ? 0 : Math.sin(patImpulse * Math.PI * 2) * 0.07;

    pivot.rotation.y = currentYaw;
    pivot.rotation.x = currentPitch;
    pivot.position.y = 0.56 + Math.max(0, bounceY + breathY);
    pivot.scale.set(1 + squish, 1 - squish, 1 + squish);

    const tiltFade = Math.max(0, 1 - Math.max(0, Math.abs(currentPitch) - 0.25) * 1.8);
    shadowMat.opacity = tiltFade;
    const shadowScale = Math.max(0.7, 1 - Math.max(0, bounceY + breathY) * 1.4);
    shadowDisc.scale.set(shadowScale, shadowScale, 1);

    renderer.render(scene, camera);
  }
  requestAnimationFrame(animate);
})();
