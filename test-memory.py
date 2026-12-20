"""Integration test invoked by GPT Manager --test --memory-probe on a temporary profile."""
import asyncio
import json
import os
from pathlib import Path
import subprocess
import sys
import tomllib

from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client


async def run():
    home = Path(os.environ["CODEX_HOME"])
    config = tomllib.loads((home / "config.toml").read_text(encoding="utf-8-sig"))
    name, server = next((k, v) for k, v in config["mcp_servers"].items()
                        if k.startswith("gpt_memory_"))
    folder = Path(server["cwd"]).resolve()
    # Restrict writes to the synthetic test workspace.
    if home.parent.name != "MCP test" or not folder.is_relative_to(home.parent.parent / "Memory"):
        raise ValueError("Expected the temporary GPT Manager test profile")
    note = folder / "checkpoint.md"
    if not note.read_text(encoding="utf-8").endswith("Этап & #2"):
        raise ValueError("Expected synthetic checkpoint")
    cli = subprocess.run([sys.argv[1], "mcp", "get", name, "--json"], cwd=home,
                         capture_output=True, check=True, timeout=30)
    assert json.loads(cli.stdout)["name"] == name
    params = StdioServerParameters(command=server["command"], args=server["args"],
                                  cwd=server["cwd"], env=server["env"])
    async with stdio_client(params) as (reader, writer), ClientSession(reader, writer) as client:
        await client.initialize()
        tools = {t.name for t in (await client.list_tools()).tools}
        assert set(server["enabled_tools"]) <= tools
        args = {"project": "main", "identifier": "checkpoint.md"}
        for _ in range(30):
            result = await client.call_tool("bm_read", dict(args, output_format="json"))
            if not result.is_error:
                break
            await asyncio.sleep(1)
        assert not result.is_error
        data = result.structured_content or json.loads(result.content[0].text)
        if "result" in data:
            data = data["result"]
        assert "Этап" in data["content"]
        write = dict(args, content="# Проверка MCP\n\nШаг 42", expected_checksum=data["checksum"])
        saved = await client.call_tool("bm_write", write)
        assert not saved.is_error and "Шаг 42" in note.read_text(encoding="utf-8")
        stale = await client.call_tool("bm_write", dict(write, content="stale"))
        assert stale.is_error
        read = await client.call_tool("bm_read", args)
        assert "Шаг 42" in read.content[0].text
        print("Codex config, MCP read, write and stale revision rejection OK")


asyncio.run(asyncio.wait_for(run(), 120))
