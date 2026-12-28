# Customizable Password Generator

Generate passwords from [templates](templateTextHelp.txt) with the web app or HTTP API.

## Run with Docker

```sh
docker run --rm -p 127.0.0.1:8080:8080 ghcr.io/ethan-hann/customizable-pw-generator:latest
```

Open http://localhost:8080 or check `GET /healthz`.
The container serves HTTP without authentication. Use HTTPS for remote access.
Keep templates and responses out of logs and caches.

## Generate a password

```sh
curl -G http://localhost:8080/api/Password/GetPassword --data-urlencode 'template={random:24}'
```

The JSON response includes `TemplateText` and `GeneratedPassword`.
The template and each expansion must fit within 4096 characters.
