"use client"

import * as React from "react"
import { cn } from "@/lib/utils"
import { Switch as SwitchPrimitive } from "radix-ui"

function Switch({
  className,
  size = "default",
  ...props
}: React.ComponentProps<typeof SwitchPrimitive.Root> & {
  size?: "sm" | "default"
}) {
  const gripId = React.useId().replace(/:/g, "")

  return (
    <SwitchPrimitive.Root
      data-slot="switch"
      data-size={size}
      className={cn(
        "tactile-switch peer group/switch inline-flex shrink-0 items-center disabled:cursor-not-allowed",
        className
      )}
      {...props}
    >
      <svg className="tactile-switch__symbols" viewBox="0 0 48 24" aria-hidden="true">
        <path className="tactile-switch__enabled" d="M10 8v8" />
        <circle className="tactile-switch__idle" cx="36" cy="12" r="3.2" />
      </svg>
      <SwitchPrimitive.Thumb
        data-slot="switch-thumb"
        className="tactile-switch__knob"
      >
        <svg className="tactile-switch__grip" viewBox="0 0 24 24" aria-hidden="true">
          <defs>
            <pattern id={`switch-grip-${gripId}`} width="4" height="4" patternUnits="userSpaceOnUse">
              <path className="grip-top" d="M0 0h4L2 2Z" />
              <path className="grip-right" d="M4 0v4L2 2Z" />
              <path className="grip-bottom" d="M4 4H0l2-2Z" />
              <path className="grip-left" d="M0 4V0l2 2Z" />
            </pattern>
          </defs>
          <circle cx="12" cy="12" r="12" fill={`url(#switch-grip-${gripId})`} />
        </svg>
      </SwitchPrimitive.Thumb>
    </SwitchPrimitive.Root>
  )
}

export { Switch }
