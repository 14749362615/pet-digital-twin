"""Record actual usage and optional operator-supplied unit estimates."""

import json
import os
from decimal import Decimal, InvalidOperation


def metering(source, kind, record):
    result = {
        "source": source,
        "model": record.get("model"),
        "requestId": record.get("requestId"),
        "providerUsage": record.get("usage", {}),
        "estimatedUSD": None,
    }
    if source == "import":
        result.update(estimatedUSD="0", basis="No provider request by this worker")
        return result
    configured = os.getenv("TWIN_REQUEST_COST_USD", "")
    if configured:
        try:
            rates = json.loads(configured)
            rate = Decimal(str(rates[kind]))
            if rate.is_finite() and rate >= 0:
                result.update(
                    estimatedUSD=str(rate),
                    basis="Operator estimate per successful request",
                )
        except (ValueError, KeyError, TypeError, InvalidOperation):
            pass
    return result
