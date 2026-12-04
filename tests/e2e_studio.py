"""Real-browser acceptance. Run explicitly with pytest tests/e2e_studio.py."""
import os
import secrets
import socket
import time
from pathlib import Path

import httpx
import pytest
from playwright.sync_api import expect, sync_playwright
from scripts.dev import launch_module

ROOT = Path(__file__).resolve().parents[1]
SAMPLE = ROOT / "resources/samples/beagle"


@pytest.fixture
def studio(tmp_path):
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        port = sock.getsockname()[1]
    origin = f"http://127.0.0.1:{port}"
    environment = {**os.environ, "TWIN_DATA_DIR": str(tmp_path / "data"), "OPENAI_API_KEY": ""}
    services = []
    try:
        for command in (
            ["uvicorn", "twin.server.app:app", "--port", str(port), "--host", "127.0.0.1"],
            ["twin.server.worker"],
        ):
            services.append(launch_module(command, environment))
        deadline = time.monotonic() + 20
        while time.monotonic() < deadline:
            try:
                if httpx.get(origin + "/api/health", timeout=1).is_success:
                    break
            except httpx.TransportError:
                time.sleep(.15)
        else:
            pytest.fail("The isolated API did not start")
        yield origin
    finally:
        for process in services:
            process.terminate()
            process.wait(timeout=10)


def test_browser_from_registration_to_world(studio):
    with sync_playwright() as pw:
        browser = pw.chromium.launch(channel=os.environ.get("TWIN_BROWSER_CHANNEL") or None)
        page = browser.new_page(viewport={"width": 1280, "height": 750}, locale="zh-CN")
        page.set_default_timeout(15000)
        errors = []
        page.on("pageerror", lambda e: errors.append(str(e)))
        page.goto(studio + "/#/register")
        password = secrets.token_urlsafe(24)
        page.get_by_label("称呼").fill("观察员")
        page.get_by_label("邮箱").fill("observatory@example.test")
        page.get_by_label("密码", exact=True).fill(password)
        page.get_by_role("button", name="创建账户").click()
        page.get_by_role("button", name="新建宠物").click()
        page.get_by_label("宠物名字").fill("Beagle")
        page.get_by_label("动物种类").select_option("dog")
        page.get_by_role("button", name="建立档案").click()
        page.locator('#upload input[type=file]').set_input_files(SAMPLE / "photo.jpg")
        page.get_by_role("button", name="上传照片").click()
        expect(page.get_by_role("button", name="质量详情")).to_be_visible()
        modeling_url = studio + "/" + page.get_by_role("link", name="建模工作室").get_attribute("href")

        for kind, filename in (("analysis","analysis.json"),("master","master.png"),("views","views.png"),("animation","sources/idle-right.png")):
            if kind == "animation":
                page.get_by_role("link", name="动作实验室").click()
                page.get_by_role("button", name="导入精灵图 / GIF").click()
            else:
                page.get_by_role("button", name="导入生成结果").click()
                page.locator('#import-form select[name=kind]').select_option(kind)
            page.locator('#import-form input[type=file]').set_input_files(SAMPLE / filename)
            page.get_by_role("button", name="提交处理").click()
            page.get_by_role("button", name="审核结果").first.click(timeout=30000)
            expect(page.get_by_role("heading", name="原始照片对照")).to_be_visible()
            page.get_by_role("button", name="确认结果").click()
            expect(page.get_by_role("dialog")).to_have_count(0)
            expect(page.get_by_role("button", name="审核结果")).to_have_count(0)
            page.get_by_role("link", name="我的宠物", exact=True).click()
            page.get_by_role("link", name="Beagle").click()

        page.get_by_role("link", name="动作实验室").click()
        page.locator('[data-play]').click()
        expect(page.locator('canvas')).to_be_visible()
        page.get_by_role("button", name="暂停").click()
        expect(page.get_by_role("button", name="播放", exact=True)).to_be_visible()
        page.get_by_role("button", name="关闭", exact=True).click()
        page.get_by_role("link", name="资产版本").click()
        page.get_by_role("button", name="查看与导出").first.click()
        with page.expect_download() as event:
            page.get_by_role("link", name="导出 ZIP 资产包").click()
        assert event.value.suggested_filename.endswith(".zip")
        page.get_by_role("button", name="关闭", exact=True).click()
        page.get_by_role("link", name="虚拟世界").click()
        page.get_by_label("Beagle").check()
        page.get_by_role("button", name="保存世界设置").click()
        expect(page.get_by_role("status")).to_have_text("世界设置已保存")
        page.reload()
        expect(page.get_by_label("Beagle")).to_be_checked()
        page.get_by_role("button", name="退出", exact=True).click()
        expect(page.get_by_role("heading", name="欢迎回来")).to_be_visible()
        # The desktop client's link must return to this pet after a browser login.
        desktop_link = browser.new_page(locale="zh-CN")
        desktop_link.goto(modeling_url)
        desktop_link.get_by_label("邮箱").fill("observatory@example.test")
        desktop_link.get_by_label("密码", exact=True).fill(password)
        desktop_link.get_by_role("button", name="进入工作室").click()
        expect(desktop_link.get_by_role("heading", name="Beagle", exact=True)).to_be_visible()
        expect(desktop_link.get_by_role("heading", name="真实照片")).to_be_visible()
        browser.close()
        assert errors == []

