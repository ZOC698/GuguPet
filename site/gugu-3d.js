import * as THREE from "three";
import { GLTFLoader } from "three/addons/loaders/GLTFLoader.js";
import { RoomEnvironment } from "three/addons/environments/RoomEnvironment.js";

(() => {
  const stage = document.getElementById("hero-stage");
  const canvas = document.getElementById("gugu-3d-canvas");
  if (!stage || !canvas) return;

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

  // Studio 3-point clay lighting
  const hemi = new THREE.HemisphereLight(0xfff9ef, 0x2548a8, 1.15);
  scene.add(hemi);

  const keyLight = new THREE.DirectionalLight(0xfff6e5, 1.65);
  keyLight.position.set(2.2, 3.2, 2.8);
  scene.add(keyLight);

  const rimLight = new THREE.DirectionalLight(0x93c5fd, 1.1);
  rimLight.position.set(-2.4, 2.1, -2.0);
  scene.add(rimLight);

  const fillLight = new THREE.DirectionalLight(0xffebb8, 0.55);
  fillLight.position.set(0, -1.2, 2.0);
  scene.add(fillLight);

  // Subtle floor shadow disc under Gugu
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
  const shadowDisc = new THREE.Mesh(
    new THREE.PlaneGeometry(0.95, 0.95),
    new THREE.MeshBasicMaterial({
      map: new THREE.CanvasTexture(shadowCanvas),
      transparent: true,
      depthWrite: false
    })
  );
  shadowDisc.rotation.x = -Math.PI / 2;
  shadowDisc.position.y = 0.005;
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

  const loader = new GLTFLoader();
  loader.load(
    "assets/models/gugu_clay_11k.glb",
    (gltf) => {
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
      root.position.set(-center.x, -box.min.y, -center.z);
      pivot.add(root);

      modelLoaded = true;
      syncVisibility();
      renderer.render(scene, camera);
    },
    undefined,
    () => {
      // Silently stay on crisp high-res PNG fallback
    }
  );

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
    targetPitch = Math.max(-0.26, Math.min(0.32, targetPitch + dy * 0.006));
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

    // Gentle scroll-linked 3D orbit (0-cost Scroll World feel while hero is in view)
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
    pivot.position.y = Math.max(0, bounceY + breathY);
    pivot.scale.set(1 + squish, 1 - squish, 1 + squish);

    const shadowScale = Math.max(0.7, 1 - pivot.position.y * 1.4);
    shadowDisc.scale.set(shadowScale, shadowScale, 1);

    renderer.render(scene, camera);
  }
  requestAnimationFrame(animate);
})();
