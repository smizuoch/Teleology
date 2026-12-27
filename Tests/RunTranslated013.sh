#!/usr/bin/env bash
# Run in a disposable extracted copy at its root. Nothing is copied into a Unity project.
set -eu
cg=${1:?Unity 6 CGIncludes}
packages=${2:?Unity project Packages directory}
out=${3:?new output directory}
mkdir -p "$out/variants" "$out/temp"
export TMPDIR="$(realpath "$out/temp")" XDG_CACHE_HOME="$out/temp" LIBGL_ALWAYS_SOFTWARE=1 LP_NUM_THREADS=3 OPENBLAS_NUM_THREADS=1
unset PYTHONOPTIMIZE
status=0
check() {
    local name=$1 script=$2
    shift 2
    if python3 -B "Tests/$script.py" "$@" > "$out/$name.log" 2>"$out/$name.err"; then
        echo "$name PASS"
    else
        echo "$name FAILED, inspect $out/$name.err" >&2
        status=1
    fi
}
gpv="$packages/red.sim.particlevolumes"
check SDShaderVariants SDShaderVariants "$cg" "$out/variants"
check sdk_drawing sdk_drawing "$packages/com.vrchat.worlds"
check particle_render particle_render "$cg" "$gpv"
check particle_prefabs particle_prefabs "$cg" "$gpv"
check native_render native_render "$cg" "$packages/com.vrchat.base"
for script in Visibility13 ParticleIDs13 render_shader render_motion render_hiz render_live render_layers render_expansion render_pair render_lv_geometry render_vrclv shared_lighting particle_occlusion SDOccRender transparent_render SDOccUnlit native_kernel compile_vrclv; do
    check "$script" "$script" "$cg"
done
check shared_gamma shared_lighting "$cg" --gamma
for script in test_wall verify_gpu indirect_gpu; do
    check "$script" "$script"
done
exit "$status"