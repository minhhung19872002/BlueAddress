import { expect, test } from 'vitest'
import { directionsUrl } from './api'

test('CK-01 directions link targets the house coordinates', () => {
  expect(directionsUrl(10.5416, 106.421)).toBe('https://www.google.com/maps/dir/?api=1&destination=10.5416,106.421')
})
