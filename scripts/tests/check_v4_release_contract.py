#!/usr/bin/env python3
"""Non-publishing, fail-closed StudyOne 4.0.0 release metadata contract.

This does not replace real platform CI, device acceptance or signed-release checks.
Legacy 3.1 canary sources remain valid until the final v4 candidate is prepared.
"""
import json
from pathlib import Path
import re
import unittest
from xml.etree import ElementTree as ET

ROOT = Path(__file__).resolve().parents[2]


def read(path):
    return (ROOT / path).read_text(encoding="utf-8")


def metadata(path):
    return json.loads(read(path))


def gradle_field(name):
    hits = re.findall(r"^\s*" + re.escape(name) + r"\s*=\s*(?:\"([^\"]+)\"|(\d+))\s*$",
                      read("app/build.gradle.kts"), flags=re.MULTILINE)
    if len(hits) != 1:
        raise AssertionError(f"Android Gradle {name} must appear exactly once")
    return hits[0][0] or int(hits[0][1])


def project_field(key):
    hits = re.findall(r"^\s*" + re.escape(key) + r":\s*'?([^'\n]+)'?\s*$",
                      read("ios/project.yml"), flags=re.MULTILINE)
    if len(hits) != 1:
        raise AssertionError(f"iOS project {key} must appear exactly once")
    return hits[0].rstrip()


def desktop_version(project):
    # Legacy desktop previews did not declare a version. Do not accept
    # duplicate/conditional overrides or a version hidden in a comment.
    root = ET.fromstring(project)
    matches = [node for node in root.iter() if node.tag.split("}")[-1] == "Version"]
    if not matches:
        return None
    groups = [node for node in root if node.tag.split("}")[-1] == "PropertyGroup"]
    if (len(matches) != 1 or matches[0].get("Condition") is not None
            or not any(matches[0] in g and g.get("Condition") is None for g in groups)):
        raise AssertionError("Desktop version must have a single unconditional definition")
    value = (matches[0].text or "").strip()
    if not re.fullmatch(r"\d+\.\d+\.\d+(?:-[\w.-]+)?", value):
        raise AssertionError("Desktop version must be a literal version")
    return value


def check_candidate(android, ios, desktop, ios_project):
    version = desktop_version(desktop)
    names = (android["versionName"], ios["versionName"], version or "")
    if not any(name.startswith("4.") for name in names):
        return
    expected = {"4.0.0-beta.1": ("beta", 40001), "4.0.0": ("stable", 40002)}
    if len(set(names)) != 1 or names[0] not in expected:
        raise AssertionError("All three platform versions must match the single beta or Stable")
    channel, code = expected[names[0]]
    for document in (android, ios):
        if (document["channel"] != channel or type(document["versionCode"]) is not int
                or document["versionCode"] != code):
            raise AssertionError("Candidate version code/channel mismatch")
    if channel == "stable":
        if ios.get("signed") is not True:
            raise AssertionError("Stable requires explicit signed iOS metadata")
        if re.search(r"""(?im)^\s*CODE_SIGNING_ALLOWED\s*:\s*['"]?(?:NO|FALSE|0)\b""", ios_project):
            raise AssertionError("Cannot label unsigned-only iOS output a signed Stable candidate")


class V4ReleaseContract(unittest.TestCase):
    def test_android_version_and_single_installed_app(self):
        root = metadata("version.json")
        self.assertEqual(root["versionName"], gradle_field("versionName"))
        self.assertEqual(root["versionCode"], gradle_field("versionCode"))
        self.assertEqual("com.studyone.app", gradle_field("applicationId"))
        self.assertGreater(root["versionCode"], 30001)
        self.assertIn(root["channel"], ("canary", "beta", "stable"))
        self.assertIn('signingConfig = signingConfigs.getByName("studyoneProduction")',
                      read("app/build.gradle.kts"))

    def test_ios_version_and_identity(self):
        ios = metadata("ios/version.json")
        self.assertEqual(str(ios["versionCode"]), project_field("CURRENT_PROJECT_VERSION"))
        self.assertEqual(ios["versionName"].split("-")[0], project_field("MARKETING_VERSION"))
        self.assertEqual(ios["versionName"], project_field("INFOPLIST_KEY_StudyOneVersionName"))
        self.assertIn('value: displayedAppVersion', read("ios/StudyOne/ContentView.swift"))
        self.assertEqual("com.studyone.ios", project_field("PRODUCT_BUNDLE_IDENTIFIER"))
        self.assertGreater(ios["versionCode"], 30001)
        self.assertIn(ios["channel"], ("canary", "beta", "stable"))

    def test_v4_candidate_is_atomic_and_only_one_beta(self):
        check_candidate(metadata("version.json"), metadata("ios/version.json"),
                        read("windows/StudyOne.Desktop/StudyOne.Desktop.csproj"),
                        read("ios/project.yml"))

    def test_windows_only_and_ambiguous_versions_rejected(self):
        old = {"versionName": "3.1.0-canary.7"}
        entry = "<Version>4.0.0-beta.1</Version>"
        for markup in (entry, entry + entry, '<Version Condition="x">4.0.0</Version>'):
            with self.subTest(markup=markup), self.assertRaises(AssertionError):
                check_candidate(old, old, f"<Project><PropertyGroup>{markup}</PropertyGroup></Project>", "")

    def test_stable_requires_explicit_signed_ios(self):
        stable = {"versionName": "4.0.0", "versionCode": 40002, "channel": "stable"}
        desktop = "<Project><PropertyGroup><Version>4.0.0</Version></PropertyGroup></Project>"
        for flag in (False, None, "true", 1):
            with self.subTest(signed=flag), self.assertRaises(AssertionError):
                check_candidate(stable, dict(stable, signed=flag), desktop, "")
        ios = dict(stable, signed=True)
        for setting in ("NO", "'no'", '"false"', "0"):
            with self.subTest(setting=setting), self.assertRaises(AssertionError):
                check_candidate(stable, ios, desktop, f"  CODE_SIGNING_ALLOWED: {setting}")
        check_candidate(stable, ios, desktop, "CODE_SIGNING_ALLOWED: YES")

    def test_only_one_matching_beta(self):
        beta = {"versionName": "4.0.0-beta.1", "versionCode": 40001, "channel": "beta"}
        desktop = "<Project><PropertyGroup><Version>4.0.0-beta.1</Version></PropertyGroup></Project>"
        check_candidate(beta, beta, desktop, "CODE_SIGNING_ALLOWED: NO")
        for other in (dict(beta, versionCode=40002), dict(beta, channel="stable"),
                      dict(beta, versionName="4.0.0-beta.2")):
            with self.subTest(ios=other), self.assertRaises(AssertionError):
                check_candidate(beta, other, desktop, "")
        with self.assertRaises(AssertionError):
            check_candidate(beta, beta, "<Project><!-- <Version>4.0.0-beta.1</Version> --></Project>", "")

    def test_release_policy_remains_explicitly_nonpublishing(self):
        policy = read("docs/RELEASE-4.0.0-ACCEPTANCE.md")
        for marker in ("v4.0.0-beta.1", "v4.0.0", "실기기", "OAuth",
                       "tasks/progress/details/wrongAnswers", "NOT READY"):
            self.assertIn(marker, policy)
        flow = read(".github/workflows/v4-release-contract.yml")
        self.assertIn("permissions:\n  contents: read", flow)
        self.assertIn("python3 scripts/tests/check_v4_release_contract.py", flow)
        for forbidden in ("gh release create", "gh release upload", "git push",
                          "contents: write"):
            self.assertNotIn(forbidden, flow)


if __name__ == "__main__":
    unittest.main()
