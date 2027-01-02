#!/usr/bin/env python3
"""Tries a fresh installation: one run whose check step is done by a runner.

  try-installed.py CONTROL code SETUP_CODE   creates the administrator, prints a code for a runner
  try-installed.py CONTROL run [LABEL]       runs a workflow on the runner and waits for it

Only for an installation that is thrown away afterwards."""
import json, pathlib, sys, tempfile, time, urllib.error, urllib.request

control, action = sys.argv[1].rstrip("/"), sys.argv[2]
session = pathlib.Path(tempfile.gettempdir()) / "agentflowcode-trial.session"
token = session.read_text() if action == "run" else None


def call(method, path, body=None):
    request = urllib.request.Request(f"{control}/api/{path}", method=method, data=None if body is None else json.dumps(body).encode())
    request.add_header("Content-Type", "application/json")
    if token:
        request.add_header("Authorization", f"Bearer {token}")
    try:
        answer = urllib.request.urlopen(request, timeout=30).read()
        return json.loads(answer) if answer else None
    except urllib.error.HTTPError as e:
        sys.exit(f"{method} {path}: {e.code} {e.read()[:500].decode()}")


if action == "code":
    token = call("POST", "auth/setup", {"code": sys.argv[3], "userName": "trial", "displayName": "Trial", "password": "only for this trial 1"})["token"]
    session.touch(mode=0o600)
    session.write_text(token)
    print(call("POST", "runners/codes", {})["code"])
    sys.exit()

label = sys.argv[3] if len(sys.argv) > 3 else "linux"
runners = call("GET", "runners")
print("runners:", [(r["name"], r["system"], r["labels"], r["isConnected"]) for r in runners])
yaml = f"""kind: Workflow
id: trial
title: Trial
trigger: {{ kind: OnTaskCreated }}
actions:
  - {{ kind: System, id: check, run: checks, commands: ["git log -1 --format=%h", "echo done on $(uname -s)"], needs: [{label}] }}
"""
workflow = call("POST", "workflows", {"name": f"Trial {time.time():.0f}", "description": "", "version": "1.0", "yaml": yaml})["id"]
project = call("POST", "projects", {
    "name": f"Trial {time.time():.0f}", "description": "",
    "repository": {"name": "code", "sourceType": "Git", "location": "https://github.com/2-Solution/AgentFlowCode.git", "defaultBranch": "main", "tokenEnvVar": None},
    "backlog": {"name": "Ideas", "sourceType": "Local", "baseUrl": None, "projectKey": None, "tokenEnvVar": None, "repositoryIds": None, "defaultWorkflowId": workflow}})
item = call("POST", f"projects/{project['id']}/backlogs/{project['backlogs'][0]['id']}/items", {"title": "Try it", "description": "x", "itemTypeName": "Story"})
backlog = project["backlogs"][0]
if not backlog.get("defaultWorkflowId"):
    sys.exit("the project did not keep its workflow")
call("POST", "tasks", {"projectId": project["id"], "backlogItemId": item["id"], "title": "Try it", "description": "x"})
for _ in range(90):
    task = next(t for t in call("GET", "tasks") if t["projectId"] == project["id"])
    if (task["run"] or {}).get("state") in ("Completed", "Failed"):
        break
    time.sleep(1)
print("run:", task["run"])
for node in call("GET", f"tasks/{task['id']}/runs/latest")["nodes"]:
    print(f"{node['nodeId']}: {node['state']} {node['output'] or ''} {node['errorMessage'] or ''}")
sys.exit(0 if task["run"]["state"] == "Completed" else 1)
