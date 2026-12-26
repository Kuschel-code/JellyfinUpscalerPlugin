/* What the log analysis knows: one rule per known problem, for support-diagnose.js.
 *
 * Order = priority. The first match is the answer, the rest is listed below it. `hides` names
 * rules that are only consequences of this one, so the reader gets the cause and not the echo.
 *
 *   re     finds the problem; the matched line is shown as proof
 *   at     where to act (key of AREAS)
 *   en/de  [problem, cause, steps[]]; {1} = capture group, {gid} = group ID named in the log
 *   ok     harmless message: it is explained, but never presented as the problem
 *   check  key of CHECKS, or omitted
 * Every step has to be something the reader can do. tests/support-diagnose.test.cjs runs real log
 * lines from GitHub issues through these rules and checks both languages.
 */
(function () {
  "use strict";
  var UPDATE = {
    en: "Update the image: `docker compose pull`, then `docker compose up -d`.",
    de: "Image aktualisieren: `docker compose pull`, dann `docker compose up -d`."
  };
  var AREAS = {
    gpu: { en: "AI service container, GPU access", de: "KI-Dienst-Container, Zugriff auf die GPU" },
    image: { en: "AI service image", de: "Image des KI-Dienstes" },
    service: { en: "AI service (`docker logs`)", de: "KI-Dienst (`docker logs`)" },
    link: { en: "Connection between Jellyfin and the AI service", de: "Verbindung zwischen Jellyfin und dem KI-Dienst" },
    plugin: { en: "Plugin in Jellyfin", de: "Plugin in Jellyfin" },
    disk: { en: "Storage", de: "Speicherplatz" },
    ffmpeg: { en: "FFmpeg on the Jellyfin server", de: "FFmpeg auf dem Jellyfin-Server" },
    browser: { en: "Browser that plays the video", de: "Browser, der das Video abspielt" },
    docker: { en: "Docker on the host", de: "Docker auf dem Host" }
  };
  var CHECKS = {
    gpu: { en: "Load an ONNX model, then open `http://<server>:5000/status`. `using_gpu` must be `true`.",
      de: "Ein ONNX-Modell laden und `http://<Server>:5000/status` öffnen. Dort muss `using_gpu` auf `true` stehen." },
    link: { en: "Dashboard → Plugins → AI Upscaler → Test Connection must succeed.",
      de: "Dashboard → Plugins → AI Upscaler → Test Connection muss erfolgreich sein." },
    clip: { en: "Run the same job again with a short clip.", de: "Denselben Auftrag mit einem kurzen Clip wiederholen." },
    play: { en: "Reload the tab with Ctrl+F5 and play the video again.", de: "Den Tab mit Strg+F5 neu laden und das Video erneut abspielen." },
    plugin: { en: "After the restart the plugin must show as Active under Dashboard → Plugins.",
      de: "Nach dem Neustart muss das Plugin unter Dashboard → Plugins als aktiv erscheinen." }
  };
  var RULES = [
    // --- Docker on the host -----------------------------------------------------------------
    { id: "port-in-use", kb: "docker-unreachable", at: "docker", check: "link",
      re: /port is already allocated|address already in use|ports are not available/i,
      en: ["Port 5000 is already taken, so the AI service cannot start.", "Another program or an old container uses the port.", [
        "Find it: `docker ps --filter publish=5000`. If that lists nothing: `sudo ss -ltnp | grep :5000`.",
        "Stop the old container, or publish another port in compose: `ports: [\"5001:5000\"]`.",
        "`docker compose up -d`. With another port, change the AI service URL in the plugin as well."]],
      de: ["Port 5000 ist schon belegt, deshalb startet der KI-Dienst nicht.", "Ein anderes Programm oder ein alter Container nutzt den Port.", [
        "Verursacher suchen: `docker ps --filter publish=5000`. Zeigt das nichts: `sudo ss -ltnp | grep :5000`.",
        "Den alten Container stoppen oder in der Compose-Datei einen anderen Port veröffentlichen: `ports: [\"5001:5000\"]`.",
        "`docker compose up -d`. Bei einem anderen Port auch die Adresse des KI-Dienstes im Plugin ändern."]] },
    { id: "tag-missing", kb: "docker-images", at: "docker",
      re: /manifest (?:for \S+ )?(?:not found|unknown)|manifest unknown|jellyfin-ai-upscaler:\S+: not found/i,
      en: ["Docker cannot find this image tag.", "The tag is misspelled or outdated. docker5 and docker6 tags no longer exist.", [
        "Use one of these tags: `docker7` (NVIDIA), `docker7-amd`, `docker7-intel`, `docker7-vulkan`, `docker7-cpu`, `docker7-apple`.",
        "The full name is `kuscheltier/jellyfin-ai-upscaler:docker7-intel`, for example.",
        "`docker compose pull`, then `docker compose up -d`."]],
      de: ["Docker findet dieses Image-Tag nicht.", "Das Tag ist falsch geschrieben oder veraltet. docker5 und docker6 gibt es nicht mehr.", [
        "Eines dieser Tags verwenden: `docker7` (NVIDIA), `docker7-amd`, `docker7-intel`, `docker7-vulkan`, `docker7-cpu`, `docker7-apple`.",
        "Vollständig heißt es zum Beispiel `kuscheltier/jellyfin-ai-upscaler:docker7-intel`.",
        "`docker compose pull`, dann `docker compose up -d`."]] },
    { id: "wrong-cpu-arch", kb: "docker-images", at: "docker",
      re: /no matching manifest for linux\/arm|exec format error|requested image's platform \(linux\/amd64\) does not match/i,
      en: ["This image is not built for the processor of your server.", "The NVIDIA, AMD and Intel images exist only for x86-64 (amd64). Your server is ARM.", [
        "On ARM use `docker7-cpu` or `docker7-vulkan`, on a Mac `docker7-apple`.", UPDATE.en]],
      de: ["Dieses Image passt nicht zum Prozessor deines Servers.", "Die Images für NVIDIA, AMD und Intel gibt es nur für x86-64 (amd64). Dein Server ist ein ARM-System.", [
        "Auf ARM `docker7-cpu` oder `docker7-vulkan` verwenden, auf einem Mac `docker7-apple`.", UPDATE.de]] },
    { id: "nvidia-toolkit", kb: "nvidia-error", at: "docker", check: "gpu", hides: ["cuda-library", "cpu-fallback"],
      re: /could not select device driver|unknown or invalid runtime name: nvidia|unknown runtime specified nvidia|nvidia-container-cli[^\n]*/i,
      en: ["Docker cannot pass the NVIDIA card to the container.", "The NVIDIA Container Toolkit is missing on the host, or Docker does not know it yet.", [
        "Check the driver on the host: `nvidia-smi` must list the card.",
        "Install the NVIDIA Container Toolkit on the host.",
        "Register it: `sudo nvidia-ctk runtime configure --runtime=docker`, then `sudo systemctl restart docker`.",
        "Recreate the container: `docker compose up -d --force-recreate`."]],
      de: ["Docker kann die NVIDIA-Karte nicht an den Container geben.", "Auf dem Host fehlt das NVIDIA Container Toolkit, oder Docker kennt es noch nicht.", [
        "Treiber auf dem Host prüfen: `nvidia-smi` muss die Karte anzeigen.",
        "Das NVIDIA Container Toolkit auf dem Host installieren.",
        "Eintragen: `sudo nvidia-ctk runtime configure --runtime=docker`, dann `sudo systemctl restart docker`.",
        "Container neu erstellen: `docker compose up -d --force-recreate`."]] },
    { id: "no-dri-windows", kb: "intel-arc-wsl2", at: "docker",
      re: /error gathering device information[^\n]*\/dev\/(?:dri|kfd)[^\n]*/i,
      en: ["The host has no `/dev/dri` or `/dev/kfd` that Docker could pass on.", "The device exists only on Linux with a loaded GPU driver. Docker Desktop on Windows and macOS has none.", [
        "On Linux: `ls -l /dev/dri` must list `renderD128`. If not, install the GPU driver of your distribution or pass the GPU to the VM.",
        "On Windows or macOS: remove the `devices:` lines and use `docker7-cpu`, or run the service without Docker. Its Windows version uses DirectX 12, the Mac version Core ML."]],
      de: ["Der Host hat kein `/dev/dri` oder `/dev/kfd`, das Docker weitergeben könnte.", "Das Gerät gibt es nur unter Linux mit geladenem Grafiktreiber. Docker Desktop unter Windows und macOS hat keins.", [
        "Unter Linux: `ls -l /dev/dri` muss `renderD128` zeigen. Sonst den Grafiktreiber der Distribution installieren oder die GPU an die VM durchreichen.",
        "Unter Windows oder macOS: die Zeilen `devices:` entfernen und `docker7-cpu` nutzen, oder den Dienst ohne Docker starten. Unter Windows nutzt er DirectX 12, auf dem Mac Core ML."]] },

    // --- memory and storage ------------------------------------------------------------------
    { id: "disk-full", kb: "job-problem", at: "disk", check: "clip", hides: ["ffmpeg-exit"],
      re: /no space left on device|insufficient disk space[^\n]*|errno 28\b|enospc/i,
      en: ["The disk is full.", "The new film is written next to the original and is often larger than it. Plugin versions before 1.8.3.44 also saved every frame as a picture, which took several hundred GB.", [
        "Look for the full disk: `df -h`, and inside the containers `docker exec <container> df -h`.",
        "Free space there. A copy often needs one to three times the size of the original.",
        "Update the plugin to 1.8.3.44 or newer. It needs no temporary space for frames."]],
      de: ["Der Speicherplatz ist voll.", "Der neue Film wird neben das Original geschrieben und ist oft größer. Plugin-Versionen vor 1.8.3.44 speicherten zusätzlich jedes Einzelbild, das brauchte mehrere hundert GB.", [
        "Den vollen Datenträger suchen: `df -h`, in den Containern `docker exec <container> df -h`.",
        "Dort Platz schaffen. Eine Kopie braucht oft das Ein- bis Dreifache des Originals.",
        "Das Plugin auf 1.8.3.44 oder neuer aktualisieren. Es braucht keinen Zwischenspeicher für Bilder mehr."]] },
    { id: "gpu-memory", kb: "choose-model", at: "gpu", check: "clip",
      re: /cuda (?:out of memory|oom)[^\n]*|cuda_error_out_of_memory|failed to allocate memory for requested buffer|hip out of memory|vk_error_out_of_device_memory|cl_mem_object_allocation_failure|cl_out_of_resources/i,
      en: ["The graphics card has run out of memory.", "The model and the picture size together need more video memory than is free.", [
        "Pick a smaller model: `nomosuni-compact-x2` or `fsrcnn-x2`.",
        "Free video memory: end other programs on the GPU. `nvidia-smi` shows them on NVIDIA cards.",
        "Set `MAX_CONCURRENT_REQUESTS=1` for the container and recreate it."]],
      de: ["Der Grafikspeicher ist voll.", "Modell und Bildgröße brauchen zusammen mehr Grafikspeicher, als frei ist.", [
        "Ein kleineres Modell wählen: `nomosuni-compact-x2` oder `fsrcnn-x2`.",
        "Grafikspeicher freimachen: andere Programme auf der GPU beenden. Bei NVIDIA zeigt `nvidia-smi` sie an.",
        "Für den Container `MAX_CONCURRENT_REQUESTS=1` setzen und ihn neu erstellen."]] },
    { id: "ram", kb: "choose-model", at: "service", check: "clip", hides: ["connection", "service-down"],
      re: /oomkilled["': ]*true|exit(?:ed)?(?: with)? code:? 137|out of memory: killed|\bstd::bad_alloc|\bmemoryerror\b/i,
      en: ["The AI service was ended because memory ran out.", "The model and parallel frames need more RAM than the server or the container limit allows.", [
        "Set `MAX_CONCURRENT_REQUESTS=1` for the container.",
        "Pick a smaller model, such as `fsrcnn-x2` or `nomosuni-compact-x2`.",
        "If the server has RAM to spare, remove a `mem_limit` line from compose, then `docker compose up -d`."]],
      de: ["Der KI-Dienst wurde beendet, weil der Arbeitsspeicher voll war.", "Modell und parallele Bilder brauchen mehr RAM, als der Server oder das Limit des Containers erlaubt.", [
        "Für den Container `MAX_CONCURRENT_REQUESTS=1` setzen.",
        "Ein kleineres Modell wählen, etwa `fsrcnn-x2` oder `nomosuni-compact-x2`.",
        "Hat der Server noch RAM frei, eine Zeile `mem_limit` aus der Compose-Datei entfernen, dann `docker compose up -d`."]] },

    // --- GPU access ---------------------------------------------------------------------------
    { id: "kfd-missing", kb: "amd-vulkan", at: "gpu", check: "gpu", hides: ["rocm", "openvino-gpu", "cpu-fallback"],
      re: /no \/dev\/kfd in the container/i,
      en: ["The container does not get the AMD compute device `/dev/kfd`.", "ROCm needs two devices, `/dev/kfd` and `/dev/dri`. Only one or none is passed on.", [
        "Add to the service in compose: `devices: [\"/dev/kfd:/dev/kfd\", \"/dev/dri:/dev/dri\"]`.",
        UPDATE.en + " From 1.8.3.44 on the container finds the groups of the devices by itself.",
        "`docker compose up -d`."]],
      de: ["Der Container bekommt das AMD-Rechengerät `/dev/kfd` nicht.", "ROCm braucht zwei Geräte, `/dev/kfd` und `/dev/dri`. Davon wird nur eins oder keins durchgereicht.", [
        "Beim Dienst in der Compose-Datei ergänzen: `devices: [\"/dev/kfd:/dev/kfd\", \"/dev/dri:/dev/dri\"]`.",
        UPDATE.de + " Ab 1.8.3.44 findet der Container die Gruppen der Geräte selbst.",
        "`docker compose up -d`."]] },
    { id: "gpu-lxc", kb: "gpu-device-not-available", at: "docker", check: "gpu", hides: ["gpu-group", "openvino-gpu", "rocm", "cpu-fallback", "dri-missing", "write-denied"],
      re: /came without a group \(GID 65534\)[^\n]*|(?:belongs to|owned by) GID \[?65534[^\n]*/i,
      en: ["The GPU lost its group on the way into the LXC, so nobody in the container may use it.", "An unprivileged LXC does this when `/dev/dri` is mounted with `lxc.mount.entry`.", [
        "In the LXC run `getent group render` and note the number.",
        "On Proxmox open `/etc/pve/lxc/<id>.conf`, remove the `lxc.mount.entry` line of `/dev/dri` and add `dev0: /dev/dri/renderD128,gid=<number>`.",
        "Restart the LXC."]],
      de: ["Die GPU hat auf dem Weg in den LXC ihre Gruppe verloren, deshalb darf sie dort niemand benutzen.", "Das passiert in einem unprivilegierten LXC, wenn `/dev/dri` mit `lxc.mount.entry` eingebunden ist.", [
        "Im LXC `getent group render` ausführen und die Nummer merken.",
        "In Proxmox `/etc/pve/lxc/<id>.conf` öffnen, die Zeile `lxc.mount.entry` für `/dev/dri` entfernen und `dev0: /dev/dri/renderD128,gid=<Nummer>` eintragen.",
        "Den LXC neu starten."]] },
    { id: "gpu-group", kb: "gpu-device-not-available", at: "gpu", check: "gpu", hides: ["openvino-gpu", "rocm", "cpu-fallback", "dri-missing", "write-denied"],
      re: /belongs to GID|owned by GID|may not open it|can(?:not|'t) open it|permission denied[^\n]*\/dev\/(?:dri|kfd)|\/dev\/(?:dri|kfd)[^\n]*permission denied|cannot open[^\n]*renderd\d+|cannot read \/dev\/dri/i,
      en: ["The container sees the GPU but is not allowed to use it.", "The device belongs to a group of the host. Images from 1.8.3.44 on join that group by themselves, unless a `user:` line stops them.", [
        UPDATE.en, "Remove the lines `user:` and `group_add:` of the AI service from compose, then `docker compose up -d`.",
        "Only if you have to keep `user:`: {gidstep}"]],
      de: ["Der Container sieht die GPU, darf sie aber nicht benutzen.", "Das Gerät gehört einer Gruppe des Hosts. Images ab 1.8.3.44 treten dieser Gruppe selbst bei, außer eine Zeile `user:` verhindert es.", [
        UPDATE.de, "Die Zeilen `user:` und `group_add:` beim KI-Dienst aus der Compose-Datei entfernen, dann `docker compose up -d`.",
        "Nur wenn `user:` bleiben muss: {gidstep}"]] },
    { id: "cap-drop", kb: "docker-images", at: "docker", check: "gpu",
      re: /may not switch to user[^\n]*/i,
      en: ["The container is not allowed to change to its own user.", "It starts as root, looks up the GPU and the folders and then gives up these rights. `cap_drop: ALL` forbids that step.", [
        "Easiest: remove `cap_drop:` of the AI service from compose.",
        "Or keep it and add the `user:` line the message names. Then you also have to enter the group of the GPU with `group_add:`.",
        "`docker compose up -d`."]],
      de: ["Der Container darf nicht zu seinem eigenen Benutzer wechseln.", "Er startet als root, sucht GPU und Ordner und gibt diese Rechte dann ab. `cap_drop: ALL` verbietet diesen Schritt.", [
        "Am einfachsten: `cap_drop:` beim KI-Dienst aus der Compose-Datei entfernen.",
        "Oder behalten und die Zeile `user:` eintragen, die in der Meldung steht. Dann muss auch die Gruppe der GPU mit `group_add:` hinein.",
        "`docker compose up -d`."]] },
    { id: "dri-missing", kb: "gpu-device-not-available", at: "gpu", check: "gpu", hides: ["openvino-gpu", "cpu-fallback"],
      re: /no \/dev\/dri render node|USE_GPU=true but no GPU detected/i,
      en: ["No GPU is passed to the container.", "The image wants to use a GPU, but the container has no device for it.", [
        "Intel, AMD and Vulkan: add `devices: [\"/dev/dri:/dev/dri\"]` in compose, for AMD ROCm also `/dev/kfd`.",
        "NVIDIA: start with `--gpus all` or the `deploy: … devices: driver: nvidia` block.",
        "On a NAS or in a VM, `ls /dev/dri` on the host must list `renderD128`. Otherwise pass the GPU to the VM first.",
        "`docker compose up -d`."]],
      de: ["An den Container wird keine GPU durchgereicht.", "Das Image möchte eine GPU nutzen, aber im Container gibt es kein Gerät dafür.", [
        "Intel, AMD und Vulkan: in der Compose-Datei `devices: [\"/dev/dri:/dev/dri\"]` ergänzen, für AMD ROCm zusätzlich `/dev/kfd`.",
        "NVIDIA: mit `--gpus all` oder dem Block `deploy: … devices: driver: nvidia` starten.",
        "Auf einem NAS oder in einer VM muss `ls /dev/dri` auf dem Host `renderD128` zeigen. Sonst zuerst die GPU an die VM durchreichen.",
        "`docker compose up -d`."]] },
    { id: "nvml-mismatch", kb: "nvidia-error", at: "docker", check: "gpu", hides: ["cuda-library", "cpu-fallback"],
      re: /failed to initialize nvml[^\n]*|driver\/library version mismatch|nvidia-smi has failed/i,
      en: ["The NVIDIA driver on the host does not respond.", "This usually happens after a driver update without a restart.", [
        "Restart the host.", "`nvidia-smi` on the host must list the card. If not, reinstall the driver.",
        "Then `docker compose up -d --force-recreate`."]],
      de: ["Der NVIDIA-Treiber auf dem Host antwortet nicht.", "Das passiert meist nach einem Treiber-Update ohne Neustart.", [
        "Den Host neu starten.", "`nvidia-smi` auf dem Host muss die Karte anzeigen. Sonst den Treiber neu installieren.",
        "Danach `docker compose up -d --force-recreate`."]] },
    { id: "cuda-driver-old", kb: "nvidia-error", at: "docker", check: "gpu", hides: ["cpu-fallback"],
      re: /cuda driver version is insufficient[^\n]*|unsatisfied condition: cuda/i,
      en: ["The NVIDIA driver on the host is too old for this image.", "The CUDA version in the image needs a newer driver.", [
        "Update the NVIDIA driver on the host, not in the container.", "Restart the host and check `nvidia-smi`.",
        "`docker compose up -d --force-recreate`."]],
      de: ["Der NVIDIA-Treiber auf dem Host ist zu alt für dieses Image.", "Die CUDA-Version im Image braucht einen neueren Treiber.", [
        "Den NVIDIA-Treiber auf dem Host aktualisieren, nicht im Container.", "Den Host neu starten und `nvidia-smi` prüfen.",
        "`docker compose up -d --force-recreate`."]] },
    { id: "cuda-library", kb: "nvidia-error", at: "gpu", check: "gpu", hides: ["cpu-fallback"],
      re: /libcuda\.so[^\n]*(?:cannot open|not found)[^\n]*|no cuda-capable device/i,
      en: ["The container has no access to the NVIDIA driver.", "It was started without the NVIDIA runtime.", [
        "Start it with `--gpus all`, or add the `deploy: … devices: driver: nvidia` block in compose.",
        "Test: `docker exec <container> nvidia-smi` must list the card.",
        "If it does not, install the NVIDIA Container Toolkit on the host."]],
      de: ["Der Container hat keinen Zugriff auf den NVIDIA-Treiber.", "Er wurde ohne die NVIDIA-Laufzeit gestartet.", [
        "Mit `--gpus all` starten oder in der Compose-Datei den Block `deploy: … devices: driver: nvidia` ergänzen.",
        "Test: `docker exec <container> nvidia-smi` muss die Karte anzeigen.",
        "Klappt das nicht, das NVIDIA Container Toolkit auf dem Host installieren."]] },
    { id: "tensorrt", kb: "nvidia-error", at: "image", check: "gpu", hides: ["cpu-fallback"],
      re: /tensorrt[^\n]*cannot open shared object[^\n]*|please install tensorrt libraries[^\n]*|libnv(?:infer|onnxparser)\.so[^\n]*|tryGetProviderInfo_TensorRT/i,
      en: ["TensorRT cannot start, because its libraries are not in the image.", "TensorRT is an optional extra and off by default. `SKIP_TENSORRT=false` or an old image turns it on.", [
        "Remove `SKIP_TENSORRT=false` from the container settings, or set it to `true`. CUDA then does the work.", UPDATE.en]],
      de: ["TensorRT startet nicht, weil seine Bibliotheken im Image fehlen.", "TensorRT ist eine Zusatzoption und normalerweise aus. `SKIP_TENSORRT=false` oder ein altes Image schaltet es ein.", [
        "`SKIP_TENSORRT=false` aus den Einstellungen des Containers entfernen oder auf `true` setzen. Dann rechnet CUDA.", UPDATE.de]] },
    { id: "rocm-library", kb: "amd-vulkan", at: "image", check: "gpu", hides: ["rocm", "cpu-fallback"],
      re: /rocm execution provider cannot be loaded[^\n]*|lib(?:amdhip64|hipblas|migraphx)[^\n]*(?:not found|cannot open)[^\n]*|build fail[^\n]*rocm[^\n]*|rocmexecutionprovider (?:is )?missing/i,
      en: ["The ROCm libraries in this image do not fit together.", "This is a fault of older `docker7-amd` images, not of your setup.", [
        UPDATE.en, "`docker exec <container> printenv APP_VERSION` must show 1.8.3.43 or newer."]],
      de: ["Die ROCm-Bibliotheken in diesem Image passen nicht zusammen.", "Das ist ein Fehler älterer `docker7-amd`-Images, nicht deiner Einrichtung.", [
        UPDATE.de, "`docker exec <container> printenv APP_VERSION` muss 1.8.3.43 oder neuer zeigen."]] },
    { id: "rocm", kb: "amd-vulkan", at: "gpu", check: "gpu", hides: ["cpu-fallback"],
      re: /amd rocm gpu is not usable[^\n]*|hip failure \d+[^\n]*|no rocm-capable device[^\n]*|ep error[\s\S]{0,400}?rocm/i,
      en: ["ROCm cannot use the AMD card.", "Either the container lacks the devices, or ROCm does not support this card. RDNA2 and newer are supported.", [
        "Pass both devices: `devices: [\"/dev/kfd:/dev/kfd\", \"/dev/dri:/dev/dri\"]`. " + UPDATE.en,
        "Test: `docker exec <container> rocminfo` must list the card.",
        "Older or integrated AMD GPU: use `docker7-vulkan` with the model `ncnn-animevideo-x2`."]],
      de: ["ROCm kann die AMD-Karte nicht nutzen.", "Entweder fehlen dem Container die Geräte, oder ROCm unterstützt diese Karte nicht. Unterstützt werden RDNA2 und neuer.", [
        "Beide Geräte durchreichen: `devices: [\"/dev/kfd:/dev/kfd\", \"/dev/dri:/dev/dri\"]`. " + UPDATE.de,
        "Test: `docker exec <container> rocminfo` muss die Karte anzeigen.",
        "Ältere oder integrierte AMD-Grafik: `docker7-vulkan` mit dem Modell `ncnn-animevideo-x2` verwenden."]] },
    { id: "wrong-image", kb: "gpu-on-cpu", at: "image", check: "gpu", hides: ["cpu-fallback"],
      re: /specified provider '(\w+)' is not in available[^\n]*|azureexecutionprovider(?![\s\S]*(?:cuda|openvino|rocm)executionprovider)/i,
      en: ["This image does not contain the GPU support you need.", "The container runs the CPU image or the image of another GPU vendor.", [
        "Pick the matching tag: NVIDIA `docker7`, AMD `docker7-amd`, Intel `docker7-intel`.",
        "Change it in compose, then `docker compose pull` and `docker compose up -d`."]],
      de: ["Dieses Image enthält nicht die passende GPU-Unterstützung.", "Der Container nutzt das CPU-Image oder das Image eines anderen GPU-Herstellers.", [
        "Das passende Tag wählen: NVIDIA `docker7`, AMD `docker7-amd`, Intel `docker7-intel`.",
        "In der Compose-Datei ändern, dann `docker compose pull` und `docker compose up -d`."]] },
    { id: "intel-old-gpu", kb: "gpu-device-not-available", at: "image", check: "gpu", hides: ["openvino-gpu", "cpu-fallback"],
      re: /programbuilder build failed|compute runtime in the image may not support this gpu[^\n]*|clinfo returned no platforms/i,
      en: ["The Intel driver in the image does not start your GPU.", "Intel removed HD and UHD Graphics up to the 10th generation from its current driver. Images from 1.8.3.43 on include the older driver as well.", [
        UPDATE.en, "In a VM, also check that the GPU is passed through completely: `docker exec <container> clinfo -l` must list it."]],
      de: ["Der Intel-Treiber im Image startet deine GPU nicht.", "Intel hat HD und UHD Graphics bis zur 10. Generation aus dem aktuellen Treiber entfernt. Images ab 1.8.3.43 enthalten zusätzlich den älteren Treiber.", [
        UPDATE.de, "In einer VM außerdem prüfen, ob die GPU vollständig durchgereicht wird: `docker exec <container> clinfo -l` muss sie anzeigen."]] },
    { id: "openvino-gpu", kb: "gpu-device-not-available", at: "gpu", check: "gpu", hides: ["cpu-fallback"],
      re: /device gpu is not available|openvino gpu is not usable[^\n]*|openvino (?:is )?running on the cpu device[^\n]*|ep error[\s\S]{0,400}?openvino/i,
      en: ["OpenVINO finds no usable Intel GPU and continues on the CPU.", "Either the container may not open the GPU, or the image is too old for your GPU.", [
        "Pass the GPU: `devices: [\"/dev/dri:/dev/dri\"]`.",
        UPDATE.en + " From 1.8.3.44 on it finds the group of the GPU by itself and has the driver for older Intel graphics too.",
        "Still on the CPU? Open `http://<server>:5000/doctor` and paste the output here."]],
      de: ["OpenVINO findet keine nutzbare Intel-GPU und rechnet auf der CPU weiter.", "Entweder darf der Container die GPU nicht öffnen, oder das Image ist zu alt für deine GPU.", [
        "Die GPU durchreichen: `devices: [\"/dev/dri:/dev/dri\"]`.",
        UPDATE.de + " Ab 1.8.3.44 findet es die Gruppe der GPU selbst und enthält auch den Treiber für ältere Intel-Grafik.",
        "Läuft es weiter auf der CPU? `http://<Server>:5000/doctor` öffnen und die Ausgabe hier einfügen."]] },
    { id: "gpu-test-failed", kb: "gpu-on-cpu", at: "gpu", check: "gpu", hides: ["cpu-fallback"],
      re: /gpu inference verification failed:?\s*([^\n]{0,160})|a test inference on it failed[^\n]*/i,
      en: ["The GPU starts, but its first test calculation fails.", "The service then uses the CPU on purpose, so that no broken pictures appear.", [
        "Test another model: `nomosuni-compact-x2`. If it works, the first model does not suit this GPU.",
        "Update the GPU driver on the host and restart it.", UPDATE.en]],
      de: ["Die GPU startet, scheitert aber an der ersten Testberechnung.", "Der Dienst nutzt dann absichtlich die CPU, damit keine kaputten Bilder entstehen.", [
        "Ein anderes Modell testen: `nomosuni-compact-x2`. Läuft es, passt das erste Modell nicht zu dieser GPU.",
        "Den Grafiktreiber auf dem Host aktualisieren und den Host neu starten.", UPDATE.de]] },
    { id: "cpu-fallback", kb: "gpu-device-not-available", at: "gpu", check: "gpu",
      re: /falling back to \[?['"]?cpuexecutionprovider|session created but only cpu active/i,
      en: ["The AI service runs on the CPU instead of the GPU.", "The GPU could not start. The reason is a few lines above this message, or in `/doctor`.", [
        "Open `http://<server>:5000/doctor` and paste the whole output here. It names the failing part.",
        "On Intel and AMD the cause is often access to the GPU. " + UPDATE.en]],
      de: ["Der KI-Dienst rechnet auf der CPU statt auf der GPU.", "Die GPU konnte nicht starten. Der Grund steht wenige Zeilen über dieser Meldung oder in `/doctor`.", [
        "`http://<Server>:5000/doctor` öffnen und die ganze Ausgabe hier einfügen. Dort steht, welcher Teil scheitert.",
        "Bei Intel und AMD liegt es oft am Zugriff auf die GPU. " + UPDATE.de]] },

    // --- access and connection -----------------------------------------------------------------
    { id: "token-none", kb: "api-token", at: "link", check: "link", hides: ["token-wrong"],
      re: /no api auth configured[^\n]*|api[_ ]token not configured[^\n]*/i,
      en: ["The AI service has no API token and therefore rejects every request.", "Without a token, anyone in the network could use the service. So it stays closed until you set one.", [
        "Think of a long random token and set it for the container: `API_TOKEN=<your token>`.",
        "`docker compose up -d`.",
        "Enter the same token in the plugin under AI Service API Token and save."]],
      de: ["Der KI-Dienst hat kein API-Token und lehnt deshalb jede Anfrage ab.", "Ohne Token könnte jeder im Netzwerk den Dienst nutzen. Deshalb bleibt er zu, bis du eins setzt.", [
        "Ein langes, zufälliges Token ausdenken und dem Container geben: `API_TOKEN=<dein Token>`.",
        "`docker compose up -d`.",
        "Dasselbe Token im Plugin unter AI Service API Token eintragen und speichern."]] },
    { id: "token-wrong", kb: "api-token", at: "link", check: "link",
      re: /invalid or missing api token|"(?:post|get) \/(?:upscale|models|status)[^"\n]*" 40[13]\b/i,
      en: ["The API tokens of the plugin and the AI service differ.", "The service answered, so the address is right. Only the token is wrong or missing.", [
        "Read the token of the container: look for `API_TOKEN` in your compose or .env file.",
        "Enter exactly the same value in the plugin under AI Service API Token, without spaces, and save.",
        "A token created in the plugin can expire. Then create a new one."]],
      de: ["Die API-Token von Plugin und KI-Dienst stimmen nicht überein.", "Der Dienst hat geantwortet, die Adresse stimmt also. Nur das Token ist falsch oder fehlt.", [
        "Das Token des Containers nachsehen: `API_TOKEN` in deiner Compose- oder .env-Datei.",
        "Genau denselben Wert im Plugin unter AI Service API Token eintragen, ohne Leerzeichen, und speichern.",
        "Ein im Plugin erstelltes Token kann ablaufen. Dann ein neues erstellen."]] },
    { id: "localhost", kb: "docker-unreachable", at: "link", check: "link", hides: ["connection", "service-down"],
      re: /(?:not reachable|not reach|refused|unreachable|failed to get|http error)[^\n]*(?:localhost|127\.0\.0\.1)(?::\d+)?[^\n]*|(?:localhost|127\.0\.0\.1):\d+\/?\)?[^\n]*(?:refused|not reachable|unreachable)[^\n]*/i,
      en: ["Jellyfin looks for the AI service at `localhost` and finds nothing there.", "If Jellyfin runs in a container, `localhost` means that container itself, not your server.", [
        "Jellyfin in Docker: put both containers in one Docker network and use the container name as address, for example `http://jellyfin-ai-upscaler:5000`.",
        "Jellyfin without Docker: `localhost` is right, but the service is not running. Check `docker ps` and `curl http://127.0.0.1:5000/health`.",
        "Save the address in the plugin."]],
      de: ["Jellyfin sucht den KI-Dienst unter `localhost` und findet dort nichts.", "Läuft Jellyfin in einem Container, meint `localhost` diesen Container selbst und nicht deinen Server.", [
        "Jellyfin in Docker: beide Container in ein gemeinsames Docker-Netzwerk legen und den Containernamen als Adresse nutzen, zum Beispiel `http://jellyfin-ai-upscaler:5000`.",
        "Jellyfin ohne Docker: `localhost` stimmt, aber der Dienst läuft nicht. `docker ps` und `curl http://127.0.0.1:5000/health` prüfen.",
        "Die Adresse im Plugin speichern."]] },
    { id: "dns", kb: "docker-unreachable", at: "link", check: "link", hides: ["connection", "service-down"],
      re: /name or service not known[^\n]*|temporary failure in name resolution|name does not resolve|no such host is known|could not resolve host[^\n]*|getaddrinfo[^\n]*/i,
      en: ["A server name cannot be resolved.", "Container names work only inside the same Docker network. If a model download fails, the container has no working DNS.", [
        "Between Jellyfin and the AI service: put both containers in the same network, or use the IP address of the server.",
        "During a model download: test `docker exec <container> curl -I https://huggingface.co`. If that fails, set `dns: [\"1.1.1.1\"]` in compose.",
        "`docker compose up -d`."]],
      de: ["Ein Servername lässt sich nicht auflösen.", "Containernamen funktionieren nur im selben Docker-Netzwerk. Scheitert ein Modell-Download, hat der Container keinen funktionierenden DNS.", [
        "Zwischen Jellyfin und KI-Dienst: beide Container ins selbe Netzwerk legen oder die IP-Adresse des Servers verwenden.",
        "Beim Modell-Download: `docker exec <container> curl -I https://huggingface.co` testen. Scheitert das, in der Compose-Datei `dns: [\"1.1.1.1\"]` setzen.",
        "`docker compose up -d`."]] },
    { id: "mixed-content", kb: "docker-unreachable", at: "browser",
      re: /mixed content[^\n]*|blocked by cors policy[^\n]*/i,
      en: ["The browser blocks the connection, not the server.", "A page opened over HTTPS may not load data over HTTP, or the other address is not allowed.", [
        "Update the plugin. Current versions send requests through Jellyfin and do not need this connection.",
        "Restart Jellyfin and reload the page with Ctrl+F5.", "Still blocked? Send the complete line from the browser console."]],
      de: ["Der Browser blockiert die Verbindung, nicht der Server.", "Eine über HTTPS geöffnete Seite darf keine Daten über HTTP laden, oder die andere Adresse ist nicht erlaubt.", [
        "Das Plugin aktualisieren. Aktuelle Versionen leiten Anfragen über Jellyfin und brauchen diese Verbindung nicht.",
        "Jellyfin neu starten und die Seite mit Strg+F5 neu laden.", "Weiter blockiert? Die vollständige Zeile aus der Browserkonsole schicken."]] },
    { id: "connection", kb: "docker-unreachable", at: "link", check: "link", hides: ["service-down"],
      re: /connection refused[^\n]*|econnrefused[^\n]*|no route to host[^\n]*|ai service (?:unreachable|not reachable)[^\n]*|could not reach docker ai service[^\n]*|unable to connect[^\n]*(?:docker|:5000)[^\n]*|http error communicating with ai service[^\n]*|ai service request \S+ failed[^\n]*/i,
      en: ["Jellyfin does not reach the AI service.", "The service is not running, or the address in the plugin is wrong.", [
        "Is it running? `docker ps` must list the container as Up. If not: `docker logs --tail 50 <container>` and paste that here.",
        "Does it answer? On the server: `curl http://127.0.0.1:5000/health`.",
        "From another device or container, `127.0.0.1` does not work. If the port starts with `127.0.0.1:` in compose, only the server itself reaches it. Use the address of the server, or a shared Docker network and `http://<container name>:5000`.",
        "Enter the working address in the plugin and save."]],
      de: ["Jellyfin erreicht den KI-Dienst nicht.", "Der Dienst läuft nicht, oder die Adresse im Plugin stimmt nicht.", [
        "Läuft er? `docker ps` muss den Container als Up zeigen. Sonst `docker logs --tail 50 <container>` ausführen und hier einfügen.",
        "Antwortet er? Auf dem Server: `curl http://127.0.0.1:5000/health`.",
        "Von einem anderen Gerät oder Container aus geht `127.0.0.1` nicht. Steht in der Compose-Datei `127.0.0.1:` vor dem Port, erreicht ihn nur der Server selbst. Die Adresse des Servers verwenden, oder ein gemeinsames Docker-Netzwerk und `http://<Containername>:5000`.",
        "Die funktionierende Adresse im Plugin eintragen und speichern."]] },

    // --- plugin installation ----------------------------------------------------------------
    { id: "plugin-checksum", kb: "install-checksum", at: "plugin", check: "plugin",
      re: /checksums? (?:mismatch|failed|did(?:n't| not) match)[^\n]*|package [^\n]*checksum[^\n]*/i,
      en: ["Jellyfin refuses the plugin download because the checksum differs.", "Jellyfin usually still has an old plugin list in its cache.", [
        "Dashboard → Plugins → Repositories: remove the AI Upscaler repository and restart Jellyfin.",
        "Add it again: `https://raw.githubusercontent.com/Kuschel-code/JellyfinUpscalerPlugin/main/repository-jellyfin.json`.",
        "Install the newest version from the catalog and restart Jellyfin."]],
      de: ["Jellyfin lehnt den Plugin-Download ab, weil die Prüfsumme abweicht.", "Meist hat Jellyfin noch eine alte Plugin-Liste im Zwischenspeicher.", [
        "Dashboard → Plugins → Repositories: das AI-Upscaler-Repository entfernen und Jellyfin neu starten.",
        "Neu hinzufügen: `https://raw.githubusercontent.com/Kuschel-code/JellyfinUpscalerPlugin/main/repository-jellyfin.json`.",
        "Die neueste Version aus dem Katalog installieren und Jellyfin neu starten."]] },
    { id: "plugin-abi", kb: "not-supported-abi", at: "plugin", check: "plugin",
      re: /not supported[^\n]*abi[^\n]*|targetabi[^\n]*|abi[^\n]*mismatch[^\n]*|missingmethodexception[^\n]*|typeloadexception[^\n]*|failed to load assembly[^\n]*|could not load file or assembly[^\n]*/i,
      en: ["Plugin and Jellyfin version do not fit together.", "Plugin 1.8.3.32 and newer need Jellyfin 12. For Jellyfin 10.11 there is 1.8.3.31.", [
        "Look up your Jellyfin version: Dashboard → General.",
        "Jellyfin 12: uninstall the plugin, restart, install the newest version from the catalog, restart again.",
        "Jellyfin 10.11: update to Jellyfin 12, or install plugin version 1.8.3.31.",
        "Installed by hand? Unpack all files of the ZIP into the plugin folder. A missing DLL causes the same message."]],
      de: ["Plugin und Jellyfin-Version passen nicht zusammen.", "Plugin 1.8.3.32 und neuer braucht Jellyfin 12. Für Jellyfin 10.11 gibt es 1.8.3.31.", [
        "Jellyfin-Version nachsehen: Dashboard → Allgemein.",
        "Jellyfin 12: Plugin deinstallieren, neu starten, die neueste Version aus dem Katalog installieren, noch einmal neu starten.",
        "Jellyfin 10.11: auf Jellyfin 12 aktualisieren oder Plugin-Version 1.8.3.31 installieren.",
        "Von Hand installiert? Alle Dateien der ZIP in den Plugin-Ordner entpacken. Eine fehlende DLL führt zur selben Meldung."]] },
    { id: "player-script", kb: "player-button-missing", at: "plugin", check: "play", hides: ["write-denied"],
      re: /cannot write to [^\n]*read-only[^\n]*|could not inject player script[^\n]*|access to the path [^\n]*index\.html[^\n]*denied/i,
      en: ["The player button is missing, because the plugin may not change Jellyfin's web page.", "Up to version 1.8.3.34 the plugin wrote into `index.html`. Newer versions do not need that.", [
        "Update the plugin: Dashboard → Plugins → AI Upscaler, then restart Jellyfin.",
        "On Jellyfin 10.11 with plugin 1.8.3.31 give Jellyfin write access instead: `sudo chown jellyfin /usr/share/jellyfin/web/index.html`, then `sudo systemctl restart jellyfin`."]],
      de: ["Der Knopf im Player fehlt, weil das Plugin die Webseite von Jellyfin nicht ändern darf.", "Bis Version 1.8.3.34 hat das Plugin in die `index.html` geschrieben. Neuere Versionen brauchen das nicht mehr.", [
        "Das Plugin aktualisieren: Dashboard → Plugins → AI Upscaler, dann Jellyfin neu starten.",
        "Bei Jellyfin 10.11 mit Plugin 1.8.3.31 stattdessen Schreibrecht geben: `sudo chown jellyfin /usr/share/jellyfin/web/index.html`, dann `sudo systemctl restart jellyfin`."]] },

    // --- models -----------------------------------------------------------------------------
    { id: "model-checksum", kb: "model-sha256-mismatch", at: "service", check: "clip",
      re: /sha-?256 mismatch[^\n]*/i,
      en: ["A downloaded model file is not the expected one and was rejected.", "The download was interrupted, or the provider has changed the file.", [
        "Start the download again.", "If it fails twice, choose another model and report the model name on GitHub."]],
      de: ["Eine heruntergeladene Modelldatei ist nicht die erwartete und wurde abgelehnt.", "Der Download wurde unterbrochen, oder der Anbieter hat die Datei geändert.", [
        "Den Download noch einmal starten.", "Scheitert er zweimal, ein anderes Modell wählen und den Modellnamen auf GitHub melden."]] },
    { id: "model-type", kb: "onnx-reshape-fp16", at: "image", check: "clip",
      re: /unexpected input data type[^\n]*|reshape[^\n]*(?:fp16|input)[^\n]*|invalid_argument[^\n]*onnx[^\n]*|onnxruntimeerror[^\n]*invalid_argument[^\n]*/i,
      en: ["The model gets data in a format it does not accept.", "Older images sent half precision (FP16) to models that need full precision.", [
        UPDATE.en, "Model you added yourself: export it with float32 input and dynamic picture size."]],
      de: ["Das Modell bekommt Daten in einem Format, das es nicht annimmt.", "Ältere Images schickten halbe Genauigkeit (FP16) an Modelle, die volle Genauigkeit brauchen.", [
        UPDATE.de, "Selbst hinzugefügtes Modell: mit float32-Eingabe und variabler Bildgröße exportieren."]] },
    { id: "model-size", kb: "onnx-reshape-fp16", at: "image", check: "clip", hides: ["model-type", "busy"],
      re: /got invalid dimensions for input[^\n]*/i,
      en: ["The model accepts only one fixed picture size, but gets another one.", "Images before 1.8.3.43 do not split the picture for such models. With a model of your own, the picture size was fixed during export.", [
        UPDATE.en, "Still there? Choose a model with a free picture size: `nomosuni-compact-x2` or `realesrgan-x4`.", "Your own model: export it again with dynamic height and width (`dynamic_axes`)."]],
      de: ["Das Modell nimmt nur eine feste Bildgröße an, bekommt aber eine andere.", "Images vor 1.8.3.43 zerlegen das Bild für solche Modelle nicht. Bei einem eigenen Modell wurde die Bildgröße beim Export festgelegt.", [
        UPDATE.de, "Immer noch da? Ein Modell mit freier Bildgröße wählen: `nomosuni-compact-x2` oder `realesrgan-x4`.", "Eigenes Modell: mit variabler Höhe und Breite neu exportieren (`dynamic_axes`)."]] },
    { id: "model-broken", kb: "import-models", at: "service", check: "clip",
      re: /invalid_?graph[^\n]*|invalid or corrupt onnx[^\n]*|protobuf parsing failed[^\n]*/i,
      en: ["The model file is damaged or not a valid ONNX model.", "The download is incomplete, or the file was exported incorrectly.", [
        "Download the model again in the plugin.", "If it is your own file, use a model from the catalog to compare."]],
      de: ["Die Modelldatei ist beschädigt oder kein gültiges ONNX-Modell.", "Der Download ist unvollständig, oder die Datei wurde falsch exportiert.", [
        "Das Modell im Plugin neu herunterladen.", "Bei einer eigenen Datei zum Vergleich ein Modell aus dem Katalog testen."]] },
    { id: "ncnn-image", kb: "docker-images", at: "image",
      re: /ncnn is not installed[^\n]*/i,
      en: ["`ncnn-` models work only in the Vulkan image.", "The container runs another image.", [
        "Either choose an ONNX model such as `nomosuni-compact-x2`,", "or change the tag to `docker7-vulkan` and run `docker compose up -d`."]],
      de: ["`ncnn-`Modelle laufen nur im Vulkan-Image.", "Der Container nutzt ein anderes Image.", [
        "Entweder ein ONNX-Modell wählen, etwa `nomosuni-compact-x2`,", "oder das Tag auf `docker7-vulkan` ändern und `docker compose up -d` ausführen."]] },
    { id: "model-files", kb: "import-models", at: "service",
      re: /is experimental\/self-host[^\n]*|needs the ncnn files[^\n]*|is not yet available(?! for this)[^\n]*/i,
      en: ["This model has no automatic download.", "There is no public source for it that the service can verify.", [
        "Choose another model from the catalog, for example `realesrgan-x4-256` or `nomosuni-compact-x2`.",
        "Or add a community model or your own file on the plugin page: Models → Import."]],
      de: ["Für dieses Modell gibt es keinen automatischen Download.", "Es fehlt eine öffentliche Quelle, die der Dienst prüfen kann.", [
        "Ein anderes Modell aus dem Katalog wählen, zum Beispiel `realesrgan-x4-256` oder `nomosuni-compact-x2`.",
        "Oder auf der Plugin-Seite ein Community-Modell oder die eigene Datei hinzufügen: Models → Import."]] },
    { id: "model-download", kb: "docker-unreachable", at: "service", check: "clip", hides: ["no-model"],
      re: /failed to (?:auto-)?download model[^\n]*|all attempts to download model[^\n]*/i,
      en: ["The AI service could not download the model.", "The container does not reach the internet, or the source is briefly unavailable.", [
        "Test: `docker exec <container> curl -I https://huggingface.co`. This must return an answer.",
        "If it fails, check DNS, proxy and firewall of the Docker host.", "If it works, start the download again later or choose another model."]],
      de: ["Der KI-Dienst konnte das Modell nicht herunterladen.", "Der Container kommt nicht ins Internet, oder die Quelle ist gerade nicht erreichbar.", [
        "Test: `docker exec <container> curl -I https://huggingface.co`. Es muss eine Antwort kommen.",
        "Scheitert das, DNS, Proxy und Firewall des Docker-Hosts prüfen.", "Klappt es, den Download später erneut starten oder ein anderes Modell wählen."]] },
    { id: "no-detector", kb: "object-masking", at: "service", check: "clip",
      re: /no detector loaded[^\n]*/i,
      en: ["Object masking is on, but no detection model is loaded.", "Masking needs its own model in addition to the upscaler.", [
        "Import a detection model on the plugin page and load it.", "Not needed? Turn object masking off."]],
      de: ["Die Objektmaskierung ist an, aber kein Erkennungsmodell geladen.", "Die Maskierung braucht zusätzlich zum Upscaler ein eigenes Modell.", [
        "Auf der Plugin-Seite ein Erkennungsmodell importieren und laden.", "Nicht benötigt? Die Objektmaskierung ausschalten."]] },
    { id: "no-model", kb: "choose-model", at: "service", check: "clip",
      re: /no model loaded[^\n]*|no ai model could be loaded[^\n]*|all provider chains failed[^\n]*|all attempts to load model[^\n]*/i,
      en: ["No model is loaded, so the service cannot upscale.", "The model was never downloaded, it failed to load, or the container was recreated without a volume for its models.", [
        "Plugin page: choose a model, download it and load it. `fsrcnn-x2` is a small one for a test.",
        "Gone after every update? Add the volume `ai-models:/app/models` in compose.",
        "If loading fails, paste the lines around it from `docker logs --tail 100 <container>`."]],
      de: ["Es ist kein Modell geladen, deshalb kann der Dienst nicht hochskalieren.", "Das Modell wurde nie heruntergeladen, ließ sich nicht laden, oder der Container wurde ohne Volume für die Modelle neu erstellt.", [
        "Plugin-Seite: ein Modell wählen, herunterladen und laden. Für einen Test eignet sich das kleine `fsrcnn-x2`.",
        "Nach jedem Update weg? In der Compose-Datei das Volume `ai-models:/app/models` ergänzen.",
        "Scheitert das Laden, die Zeilen darum aus `docker logs --tail 100 <container>` hier einfügen."]] },

    // --- playback and jobs ----------------------------------------------------------------------
    { id: "color-metadata", kb: "realtime-standby", at: "plugin", check: "play",
      re: /color metadata unavailable[^\n]*|realtime processing cannot be validated[^\n]*/i,
      en: ["Real-time upscaling stays on standby, because the colours of the video are unknown.", "Plugin versions 1.8.3.31 to 1.8.3.33 did this for every video. In newer versions Jellyfin has not stored colour information for this file yet.", [
        "Update the plugin to the newest version, restart Jellyfin and reload the tab with Ctrl+F5.", "Message still there? In Jellyfin open the film and choose ⋮ → Refresh metadata.", "Test another file. If only this one fails, its colour information is missing."]],
      de: ["Die Echtzeit-Hochskalierung bleibt auf Standby, weil die Farben des Videos unbekannt sind.", "Die Plugin-Versionen 1.8.3.31 bis 1.8.3.33 hatten das bei jedem Video. Bei neueren Versionen hat Jellyfin für diese Datei noch keine Farbangaben gespeichert.", [
        "Das Plugin auf die neueste Version aktualisieren, Jellyfin neu starten und den Tab mit Strg+F5 neu laden.", "Meldung noch da? In Jellyfin den Film öffnen und ⋮ → Metadaten aktualisieren wählen.", "Eine andere Datei testen. Scheitert nur diese, fehlen ihr die Farbangaben."]] },
    { id: "hdr", kb: "hdr-support", at: "plugin", check: "clip",
      re: /hdr (?:requires|output requires|denoise and creative|realtime and)[^\n]*|unknown transfer functions are not supported[^\n]*|dynamic hdr[^\n]*|the comparison only works with sdr[^\n]*/i,
      en: ["This HDR film uses a format or a setting the plugin does not support.", "HDR10 works in the library, saved with `libx265`. HLG, Dolby Vision, HDR10+, HDR while watching, HDR in the comparison and HDR with picture filters do not.", [
        "For HDR10 set the output codec to `libx265` and turn off the picture filters.",
        "For Dolby Vision, HDR10+ and HLG use an HDR10 or SDR version of the film.",
        "Is it an SDR film? Then its colour tags are wrong. Check it with `ffprobe`."]],
      de: ["Dieser HDR-Film nutzt ein Format oder eine Einstellung, die das Plugin nicht unterstützt.", "HDR10 funktioniert in der Bibliothek, gespeichert mit `libx265`. HLG, Dolby Vision, HDR10+, HDR beim Ansehen, HDR im Vergleich und HDR mit Bildfiltern gehen nicht.", [
        "Für HDR10 den Ausgabe-Codec auf `libx265` stellen und die Bildfilter ausschalten.",
        "Bei Dolby Vision, HDR10+ und HLG eine HDR10- oder SDR-Fassung des Films verwenden.",
        "Ist es ein SDR-Film? Dann stimmen seine Farbangaben nicht. Mit `ffprobe` prüfen."]] },
    { id: "busy", kb: "service-busy", at: "service", check: "clip", hides: ["service-down"],
      re: /rate limit exceeded[^\n]*|circuit breaker (?:open|half-open|re-opened)[^\n]*|too many concurrent requests[^\n]*|"detail"\s*:\s*"busy"|ai service is busy[^\n]*|did not produce an upscaled frame[^\n]*|http (?:503|429)[^\n]*|queue full[^\n]*/i,
      en: ["The AI service is overloaded or pausing after several errors.", "Frames arrive faster than the hardware can process them. After repeated errors the service pauses for a few seconds (HTTP 503).", [
        "Wait until the running job is done, or stop other jobs.",
        "Choose a faster model. Real time on weak hardware: `fsrcnn-x2`, or the Lanczos mode of the player.",
        "If “Circuit breaker” keeps returning, the real error is just above it in `docker logs`. Paste that part here."]],
      de: ["Der KI-Dienst ist überlastet oder macht nach mehreren Fehlern eine Pause.", "Bilder kommen schneller an, als die Hardware sie verarbeitet. Nach wiederholten Fehlern pausiert der Dienst einige Sekunden (HTTP 503).", [
        "Warten, bis der laufende Auftrag fertig ist, oder andere Aufträge stoppen.",
        "Ein schnelleres Modell wählen. Für Echtzeit auf schwacher Hardware: `fsrcnn-x2` oder den Lanczos-Modus des Players.",
        "Kommt „Circuit breaker“ immer wieder, steht der eigentliche Fehler direkt darüber in `docker logs`. Diesen Teil hier einfügen."]] },
    { id: "outside-library", kb: "select-library", at: "plugin", check: "clip",
      re: /outside every media library/i,
      en: ["The file is not in a Jellyfin library, so the plugin refuses it.", "This is a protection. Only files inside your media libraries are processed.", [
        "Add the folder to a library under Dashboard → Libraries.", "Scan the library, then start the job from there."]],
      de: ["Die Datei liegt in keiner Jellyfin-Bibliothek, deshalb lehnt das Plugin sie ab.", "Das ist ein Schutz. Verarbeitet werden nur Dateien aus deinen Medienbibliotheken.", [
        "Den Ordner unter Dashboard → Bibliotheken hinzufügen.", "Die Bibliothek scannen und den Auftrag von dort starten."]] },
    { id: "write-denied", kb: "job-problem", at: "disk", check: "clip",
      re: /(?:access to the path|permission denied|read-only file system)[^\n]*/i,
      en: ["A folder is not writable.", "The upscaled film is saved next to the original, so Jellyfin needs write access to that folder. For `/app/models` or `/app/config` the AI service needs it.", [
        "The line above names the folder. Check its owner: `ls -ld <folder>`.",
        "Film folder: give the user that runs Jellyfin write access, and in compose remove `:ro` behind this volume at Jellyfin.",
        "Folder of the AI service: " + UPDATE.en + " From 1.8.3.44 on it takes the owner of the folder by itself."]],
      de: ["Ein Ordner ist nicht beschreibbar.", "Der hochskalierte Film wird neben dem Original gespeichert, deshalb braucht Jellyfin Schreibrecht in diesem Ordner. Für `/app/models` oder `/app/config` braucht es der KI-Dienst.", [
        "Die Zeile oben nennt den Ordner. Besitzer prüfen: `ls -ld <Ordner>`.",
        "Filmordner: dem Benutzer, unter dem Jellyfin läuft, Schreibrecht geben und in der Compose-Datei `:ro` hinter diesem Volume bei Jellyfin entfernen.",
        "Ordner des KI-Dienstes: " + UPDATE.de + " Ab 1.8.3.44 übernimmt er den Besitzer des Ordners selbst."]] },
    { id: "ffmpeg-path", kb: "ffmpeg-crash", at: "ffmpeg", check: "clip", hides: ["ffmpeg-exit"],
      re: /ffmpeg\/ffprobe path still unresolved[^\n]*|no such file[^\n]*ffmpeg[^\n]*|cannot start process[^\n]*file ?name[^\n]*|ffmpeg[^\n]*no such file[^\n]*/i,
      en: ["The plugin does not find FFmpeg.", "Jellyfin has no valid FFmpeg path, or the plugin is older than 1.6.1.21.", [
        "Dashboard → Playback: the FFmpeg path must point to an existing file, usually `/usr/lib/jellyfin-ffmpeg/ffmpeg`.",
        "Update the plugin and restart Jellyfin."]],
      de: ["Das Plugin findet FFmpeg nicht.", "Jellyfin hat keinen gültigen FFmpeg-Pfad, oder das Plugin ist älter als 1.6.1.21.", [
        "Dashboard → Wiedergabe: der FFmpeg-Pfad muss auf eine vorhandene Datei zeigen, meist `/usr/lib/jellyfin-ffmpeg/ffmpeg`.",
        "Das Plugin aktualisieren und Jellyfin neu starten."]] },
    { id: "ffmpeg-input", kb: "ffmpeg-crash", at: "ffmpeg", check: "clip", hides: ["ffmpeg-exit"],
      re: /invalid data found when processing input[^\n]*|moov atom not found[^\n]*|error while decoding stream[^\n]*/i,
      en: ["FFmpeg cannot read this video file.", "The file is damaged or incomplete.", [
        "Test it: `ffmpeg -v error -i <file> -f null -`. Any output means damage.", "Replace the file or skip it. Other videos are not affected."]],
      de: ["FFmpeg kann diese Videodatei nicht lesen.", "Die Datei ist beschädigt oder unvollständig.", [
        "Testen: `ffmpeg -v error -i <Datei> -f null -`. Jede Ausgabe bedeutet einen Schaden.", "Die Datei ersetzen oder überspringen. Andere Videos sind nicht betroffen."]] },
    { id: "ffmpeg-encoder", kb: "ffmpeg-crash", at: "ffmpeg", check: "clip", hides: ["ffmpeg-exit"],
      re: /unknown encoder[^\n]*|error (?:while )?opening encoder[^\n]*|cannot load (?:libcuda|libnvidia-encode|nvcuda)[^\n]*|no (?:nvenc )?capable devices[^\n]*|openencodesessionex failed[^\n]*|error (?:creating|initializing) (?:a )?(?:mfx|the output)[^\n]*|failed to initiali[sz]e vaapi[^\n]*/i,
      en: ["The chosen video encoder does not work on this server.", "Hardware encoding needs a GPU that Jellyfin itself can use. The access of the AI service does not count.", [
        "Set the output codec in the plugin to `libx264`.",
        "For hardware encoding, pass the GPU to the Jellyfin container too and test it under Dashboard → Playback."]],
      de: ["Der gewählte Video-Encoder funktioniert auf diesem Server nicht.", "Hardware-Kodierung braucht eine GPU, die Jellyfin selbst nutzen kann. Der Zugriff des KI-Dienstes zählt dafür nicht.", [
        "Im Plugin den Ausgabe-Codec auf `libx264` stellen.",
        "Für Hardware-Kodierung die GPU auch an den Jellyfin-Container durchreichen und unter Dashboard → Wiedergabe testen."]] },

    { id: "ffmpeg-exit", kb: "ffmpeg-crash", at: "ffmpeg", check: "clip",
      re: /ffmpeg[^\n]*(?:exited|crash|failed|exit=|code [1-9])[^\n]*/i,
      en: ["FFmpeg stopped with an error.", "The reason is in the same line behind the exit code. In logs of older plugin versions it is in the lines around it.", [
        "Test another film. If only one fails, that file is damaged.",
        "Set the output codec in the plugin to `libx264` and try again. Then the encoder is ruled out.",
        "Check free space: `df -h`. If it still fails, paste the complete line here."]],
      de: ["FFmpeg wurde mit einem Fehler beendet.", "Der Grund steht in derselben Zeile hinter dem Exit-Code. Bei älteren Plugin-Versionen steht er in den Zeilen darum herum.", [
        "Einen anderen Film testen. Scheitert nur einer, ist diese Datei beschädigt.",
        "Im Plugin den Ausgabe-Codec auf `libx264` stellen und neu versuchen. Dann ist der Encoder ausgeschlossen.",
        "Freien Speicherplatz prüfen: `df -h`. Scheitert es weiter, die vollständige Zeile hier einfügen."]] },
    { id: "webgpu", kb: "realtime-webgl", at: "browser", check: "play",
      re: /navigator\.gpu missing[^\n]*|requestadapter\(\) returned null[^\n]*|webgpu adapter init threw[^\n]*|webgpu ai fatal[^\n]*|onnxruntime-web from cdn[^\n]*|all model sources failed[^\n]*/i,
      en: ["The AI mode in the browser does not start. The player uses the simple mode instead.", "The browser has no WebGPU, the page is not opened over HTTPS, or the model download is blocked.", [
        "Use a current Chrome or Edge and turn on hardware acceleration in its settings.",
        "Open Jellyfin over `https://` or on the server itself. WebGPU does not work over plain `http://`.",
        "Pause ad blockers for Jellyfin. The mode loads its files from huggingface.co and a CDN."]],
      de: ["Der KI-Modus im Browser startet nicht. Der Player nutzt stattdessen den einfachen Modus.", "Dem Browser fehlt WebGPU, die Seite ist nicht über HTTPS geöffnet, oder der Modell-Download ist blockiert.", [
        "Ein aktuelles Chrome oder Edge verwenden und in den Einstellungen die Hardwarebeschleunigung einschalten.",
        "Jellyfin über `https://` oder direkt am Server öffnen. Über einfaches `http://` funktioniert WebGPU nicht.",
        "Werbeblocker für Jellyfin pausieren. Der Modus lädt seine Dateien von huggingface.co und einem CDN."]] },
    { id: "too-slow", kb: "realtime-webgl", at: "browser", check: "play",
      re: /consecutive slow frames[^\n]*|hardware too weak[^\n]*/i,
      en: ["The device is too slow for this real-time mode.", "Too many frames in a row took too long, so the player stopped.", [
        "Choose the Lanczos mode in the player menu.", "For the best quality let the scheduled task upscale the film in advance."]],
      de: ["Das Gerät ist zu langsam für diesen Echtzeit-Modus.", "Zu viele Bilder hintereinander haben zu lange gedauert, deshalb hat der Player gestoppt.", [
        "Im Player-Menü den Modus Lanczos wählen.", "Für die beste Qualität den Film vorab über die geplante Aufgabe hochskalieren lassen."]] },
    { id: "webgl", kb: "realtime-webgl", at: "browser", check: "play",
      re: /webgl (?:not supported|context lost|not initialized)[^\n]*|failed to compile shaders/i,
      en: ["The browser cannot use the graphics card for the picture.", "Hardware acceleration is off, or the graphics driver has crashed.", [
        "Turn on hardware acceleration in the browser settings and restart the browser.", "Open `chrome://gpu`. WebGL must say “Hardware accelerated”."]],
      de: ["Der Browser kann die Grafikkarte nicht für das Bild nutzen.", "Die Hardwarebeschleunigung ist aus, oder der Grafiktreiber ist abgestürzt.", [
        "In den Browser-Einstellungen die Hardwarebeschleunigung einschalten und den Browser neu starten.", "`chrome://gpu` öffnen. Bei WebGL muss „Hardware accelerated“ stehen."]] },
    { id: "webhook", kb: "setup-doctor", at: "plugin",
      re: /webhook url rejected[^\n]*/i,
      en: ["The webhook address is refused.", "For safety the plugin sends notifications only to public addresses, not to your home network.", [
        "Use a public HTTPS address, for example of Discord or a hosted service.", "Not needed? Clear the webhook field."]],
      de: ["Die Webhook-Adresse wird abgelehnt.", "Zur Sicherheit schickt das Plugin Benachrichtigungen nur an öffentliche Adressen, nicht ins Heimnetz.", [
        "Eine öffentliche HTTPS-Adresse verwenden, zum Beispiel von Discord oder einem gehosteten Dienst.", "Nicht benötigt? Das Webhook-Feld leeren."]] },
    { id: "service-down", kb: "docker-unreachable", at: "link", check: "link",
      re: /ai service unavailable[^\n]*|(?:failed to get|could not get)[^\n]*ai service[^\n]*|service health check failed|ai service upscaling failed[^\n]*/i,
      en: ["The plugin got no usable answer from the AI service.", "This is only the plugin's side. The reason is in the log of the AI service.", [
        "Run `docker logs --tail 100 <container>` and paste the output here.",
        "`docker ps` must list the container as Up (healthy)."]],
      de: ["Das Plugin bekam vom KI-Dienst keine brauchbare Antwort.", "Das ist nur die Seite des Plugins. Der Grund steht im Log des KI-Dienstes.", [
        "`docker logs --tail 100 <container>` ausführen und die Ausgabe hier einfügen.",
        "`docker ps` muss den Container als Up (healthy) zeigen."]] },
    { id: "webroot", kb: "docker-unreachable", at: "plugin", ok: true,
      re: /webrootpath was not found[^\n]*/i,
      en: ["“WebRootPath was not found” is harmless.", "Jellyfin always writes this at startup. It has nothing to do with the plugin.", []],
      de: ["„WebRootPath was not found“ ist harmlos.", "Jellyfin schreibt das bei jedem Start. Mit dem Plugin hat es nichts zu tun.", []] }
  ];
  window.LogRules = { rules: RULES, areas: AREAS, checks: CHECKS };
})();
