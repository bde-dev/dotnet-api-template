FROM mcr.microsoft.com/devcontainers/base:ubuntu-24.04

COPY --from=jdxcode/mise /usr/local/bin/mise /usr/local/bin/

USER vscode
RUN echo 'eval "$(mise activate bash)"' >> ~/.bashrc && \
  echo 'eval "$(mise activate zsh)"' >> ~/.zshrc
USER root
