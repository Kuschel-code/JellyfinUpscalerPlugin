FROM python:3.13-slim
RUN pip install --no-cache-dir --only-binary=:all: fastapi==0.168.3 httpx==0.29.0 python-multipart==0.0.37 numpy==2.5.5 onnx==1.24.0 onnxruntime==1.32.0 opencv-python-headless==4.14.0.94
ENV PYTHONPATH=/service MODELS_DIR=/tmp/models CACHE_DIR=/tmp/cache CONFIG_DIR=/tmp/config USE_GPU=false HOME=/tmp OPENBLAS_NUM_THREADS=1
COPY benchmark.py /benchmark.py
USER 65534:65534
ENTRYPOINT ["python","-B","/benchmark.py"]
