"""Run after building Soil.UpdateTests in Release with WINE_XIV_ARCH_LINUX."""
import os
from pathlib import Path
import subprocess
import unittest

ROOT = Path(__file__).resolve().parents[1]


class PatcherLifecycle(unittest.TestCase):
    def test_dispose_allows_process_to_exit(self):
        result = subprocess.run(
            [os.environ.get('SOIL_DOTNET', 'dotnet'),
             str(ROOT / 'tests/Soil.UpdateTests/bin/Release/net10.0/Soil.UpdateTests.dll'),
             '--patcher-stop'],
            capture_output=True, text=True, timeout=5, check=True,
        )
        self.assertIn('Patcher ready; disposing', result.stdout)


if __name__ == '__main__':
    unittest.main()
