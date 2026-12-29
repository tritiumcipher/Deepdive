# CPU-only llama.cpp configuration

Runtime used in this workspace: llama.cpp v1.2.0 (`b13368`) Windows x64 CPU zip.

SHA-256 of `llama-b13368-bin-win-cpu-x64.zip`:

`6ddc1b22f4d41c191097cb1474e6ccc64d76f006c2b178cb04c61e64cddc103f`

## Launch flags

```
llama-server.exe
  -m <local-gguf>
  --host 127.0.0.1
  --port <random>
  -c 2048|4096
  -b 128
  -ub 64
  -t <configured>
  -ngl 0
  -np 1
  --cache-ram 0
  --load-mode mmap
  --offline
  --jinja
  --no-webui
  --no-mmproj
  --reasoning on
```

`--cache-ram 0` is required. The llama-server default prompt cache is 8192 MiB and would dominate RAM.

GPU offload is forced to zero. The process environment clears `CUDA_VISIBLE_DEVICES`. The CPU zip in this workspace contains no CUDA or Vulkan backend DLLs.

If a source build is required later:

```
cmake -B build -DGGML_CUDA=OFF -DGGML_VULKAN=OFF -DGGML_OPENCL=OFF -DGGML_SYCL=OFF -DGGML_HIP=OFF -DGGML_NATIVE=ON
cmake --build build --config Release --target llama-server
```
